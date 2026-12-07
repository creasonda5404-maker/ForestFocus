using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    internal enum SpotifyPhase
    {
        Off,            // not started (turned off, or nothing asked for it yet)
        NotInstalled,   // the player has not been downloaded yet
        Installing,     // downloading / updating from Spotify
        NeedsKey,       // installed, but you have not given it your key yet
        Starting,
        NeedsPairing,   // running; pick it once in the Spotify app to sign it in
        Ready,          // signed in
        Failed,
    }

    /// <summary>
    /// Runs "Soloist", Spotify's own small headless player, as a hidden helper and talks to it over its local
    /// WebSocket (127.0.0.1 only). It plays the music; Forest Focus is its screen. The player is downloaded straight
    /// from Spotify (and only installed if Spotify's signature on it is valid), your key goes to the player through
    /// its standard input and is never stored, logged or put on a command line by this app.
    /// </summary>
    internal sealed class Soloist : IDisposable
    {
        public const string DownloadUrl = "https://soloist-builds.spotifycdn.com/soloist_release_windows_x86_64.zip";
        public const string KeyPage = "https://developer.spotify.com/dashboard/soloist";

        private readonly Dispatcher _ui;
        private readonly string _root;
        private readonly Func<AppSettings> _settings;
        private readonly string _wsOverride;   // tests: talk to this address instead of starting the player
        public readonly SoloistState State = new SoloistState();

        private Process _proc;
        private ClientWebSocket _ws;
        private int _gen;                      // bumps whenever the current player / socket is abandoned
        private bool _wantRun, _disposed, _installing, _sending, _updateTried;
        private readonly Queue<string> _outbox = new Queue<string>();
        private readonly List<string> _log = new List<string>();
        private readonly List<DateTime> _restarts = new List<DateTime>();
        private static readonly Regex Stamp = new Regex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d+:\s*|^\d\d:\d\d:\d\d\.\d+\s+\w\s+\[[^\]]*\]\s*", RegexOptions.CultureInvariant);

        public SpotifyPhase Phase { get; private set; }
        /// <summary>One plain sentence about the current phase (an error, or what is being waited for); may be null.</summary>
        public string Detail { get; private set; }
        public int ExpiresInDays { get; private set; }
        public string Version { get; private set; }
        public event Action Changed;

        public Soloist(Dispatcher ui, string dataDir, Func<AppSettings> settings, string wsOverride)
        {
            _ui = ui;
            _root = Path.Combine(dataDir, "spotify");
            _settings = settings;
            _wsOverride = string.IsNullOrEmpty(wsOverride) ? null : wsOverride;
            ExpiresInDays = -1;
            Version = "";
            Phase = SpotifyPhase.Off;
        }

        private string BinDir { get { return Path.Combine(_root, "bin"); } }
        private string ExePath { get { return Path.Combine(BinDir, "soloist.exe"); } }
        private string DataDir { get { return Path.Combine(_root, "data"); } }
        private string CacheDir { get { return Path.Combine(_root, "cache"); } }
        public bool Installed { get { return _wsOverride != null || File.Exists(ExePath); } }
        public bool Running { get { return _proc != null || (_wsOverride != null && State.Connected); } }
        public string DeviceName { get { return AppSettings.CleanDeviceName(_settings().SpotifyDeviceName); } }

        private void Raise()
        {
            Action h = Changed;
            if (h != null) { try { h(); } catch (Exception) { } }
        }

        private void SetPhase(SpotifyPhase p, string detail)
        {
            Phase = p;
            Detail = detail;
            Raise();
        }

        // ================================================================================ start / stop

        /// <summary>Starts the player if it is installed and has a key; otherwise just reports what is missing.</summary>
        public void Start()
        {
            if (_disposed || _installing) return;
            _wantRun = true;
            if (_wsOverride != null)
            {
                if (_ws != null) return;
                int gen = ++_gen;
                SetPhase(SpotifyPhase.Starting, null);
                RunSocket(_wsOverride, gen);
                return;
            }
            if (_proc != null) return;
            if (!File.Exists(ExePath)) { SetPhase(SpotifyPhase.NotInstalled, null); return; }
            Launch();
        }

        public void Stop()
        {
            _wantRun = false;
            Abandon();
            SetPhase(SpotifyPhase.Off, null);
        }

        public void Restart()
        {
            Abandon();
            _restarts.Clear();
            Start();
        }

        /// <summary>Drops the socket and ends the player process; state goes back to "nothing playing".</summary>
        private void Abandon()
        {
            ++_gen;
            ClientWebSocket ws = _ws;
            _ws = null;
            if (ws != null) { try { ws.Abort(); ws.Dispose(); } catch (Exception) { } }
            _outbox.Clear();
            Process p = _proc;
            _proc = null;
            if (p != null)
            {
                try { if (!p.HasExited) p.Kill(); } catch (Exception) { }
                try { p.WaitForExit(1500); } catch (Exception) { }
                try { p.Dispose(); } catch (Exception) { }
            }
            CleanPortFiles();
            State.Connected = false;
            State.Apply("{\"type\":\"auth_state\",\"logged_in\":false,\"is_active\":false}", DateTime.UtcNow);
        }

        private void CleanPortFiles()
        {
            foreach (string f in new[] { "ws.port", "ws.addr", "soloist.pid" })
                try { File.Delete(Path.Combine(DataDir, f)); } catch (Exception) { }
        }

        /// <summary>A player left over from an earlier run (same folder) would hold the data folder's lock.</summary>
        private void EndLeftover()
        {
            try
            {
                string pidFile = Path.Combine(DataDir, "soloist.pid");
                if (!File.Exists(pidFile)) return;
                int pid;
                if (!int.TryParse(File.ReadAllText(pidFile).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out pid)) return;
                using (Process old = Process.GetProcessById(pid))
                {
                    string path = null;
                    try { path = old.MainModule.FileName; } catch (Exception) { }
                    if (path != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase))
                    {
                        old.Kill();
                        old.WaitForExit(1500);
                    }
                }
            }
            catch (Exception) { } // not running any more
        }

        private void Launch()
        {
            int gen = ++_gen;
            SetPhase(SpotifyPhase.Starting, null);
            try
            {
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(CacheDir);
                EndLeftover();
                CleanPortFiles();
                lock (_log) _log.Clear();
                int vol = Math.Max(0, Math.Min(100, _settings().SpotifyVolume));
                string args = "-n " + Quote(DeviceName) + " -w 127.0.0.1:0 -D " + Quote(DataDir) + " -C " + Quote(CacheDir) + " -z 300 -i " + vol.ToString(CultureInfo.InvariantCulture);
                var psi = new ProcessStartInfo(ExePath, args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = BinDir, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                };
                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                p.OutputDataReceived += (s, e) => OnLine(gen, e.Data);
                p.ErrorDataReceived += (s, e) => OnLine(gen, e.Data);
                p.Exited += (s, e) => _ui.BeginInvoke(new Action(() => OnExited(gen, p)));
                p.Start();
                ChildJob.Add(p);
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                _proc = p;
                WaitForPort(gen);
            }
            catch (Exception ex)
            {
                _proc = null;
                SetPhase(SpotifyPhase.Failed, "Could not start Spotify's player: " + ex.Message);
            }
        }

        private static string Quote(string s) { return "\"" + (s ?? "").Replace("\"", "").TrimEnd('\\') + "\""; }

        private void OnLine(int gen, string line)
        {
            if (line == null || gen != _gen) return;
            line = Stamp.Replace(line, "").Trim();
            if (line.Length == 0) return;
            lock (_log)
            {
                _log.Add(line);
                if (_log.Count > 80) _log.RemoveAt(0);
            }
            Match m = Regex.Match(line, @"client expires in (\d+) days", RegexOptions.CultureInvariant);
            if (m.Success)
            {
                int days = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                _ui.BeginInvoke(new Action(() => { ExpiresInDays = days; }));
            }
            Match v = Regex.Match(line, @"^soloist (\S+) build", RegexOptions.CultureInvariant);
            if (v.Success) { string ver = v.Groups[1].Value; _ui.BeginInvoke(new Action(() => { Version = ver; })); }
        }

        /// <summary>The last things the player said (for the "what went wrong" line; never contains your key).</summary>
        public string LogTail(int lines)
        {
            lock (_log) return string.Join(Environment.NewLine, _log.Skip(Math.Max(0, _log.Count - lines)).ToArray());
        }

        private async void WaitForPort(int gen)
        {
            string portFile = Path.Combine(DataDir, "ws.port");
            for (int i = 0; i < 100 && gen == _gen; i++)
            {
                await Task.Delay(120);
                if (gen != _gen) return;
                try
                {
                    if (!File.Exists(portFile)) continue;
                    int port;
                    if (int.TryParse(File.ReadAllText(portFile).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port > 0 && port < 65536)
                    {
                        RunSocket("127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture), gen);
                        return;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (gen == _gen && _proc != null) SetPhase(SpotifyPhase.Failed, "Spotify's player started but did not open its control port.");
        }

        private void OnExited(int gen, Process p)
        {
            if (gen != _gen || _proc != p) return;
            int code = -1;
            try { code = p.ExitCode; } catch (Exception) { }
            try { p.Dispose(); } catch (Exception) { }
            _proc = null;
            ++_gen;
            ClientWebSocket ws = _ws;
            _ws = null;
            if (ws != null) { try { ws.Abort(); ws.Dispose(); } catch (Exception) { } }
            CleanPortFiles();
            State.Connected = false;
            State.Apply("{\"type\":\"auth_state\",\"logged_in\":false,\"is_active\":false}", DateTime.UtcNow);
            string tail = LogTail(12);
            if (code == 10 || tail.IndexOf("expired", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Spotify's builds stop working 90 days after they were made: fetch the current one
                if (!_updateTried) { _updateTried = true; Install(); }
                else SetPhase(SpotifyPhase.Failed, "Spotify's player says it is out of date and updating it did not help.");
                return;
            }
            if (tail.IndexOf("API key setup is incomplete", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetPhase(SpotifyPhase.NeedsKey, null);
                return;
            }
            if (!_wantRun) { SetPhase(SpotifyPhase.Off, null); return; }
            DateTime now = DateTime.UtcNow;
            _restarts.RemoveAll(t => (now - t).TotalMinutes > 5);
            _restarts.Add(now);
            if (_restarts.Count <= 3)
            {
                SetPhase(SpotifyPhase.Starting, null);
                RestartLater(_gen, 1500 * _restarts.Count);
                return;
            }
            string last = LastErrorLine();
            SetPhase(SpotifyPhase.Failed, last ?? ("Spotify's player stopped (code " + code.ToString(CultureInfo.InvariantCulture) + ")."));
        }

        private async void RestartLater(int gen, int ms)
        {
            await Task.Delay(ms);
            if (gen == _gen && _wantRun && _proc == null && !_disposed && !_installing) Launch();
        }

        private string LastErrorLine()
        {
            lock (_log)
            {
                for (int i = _log.Count - 1; i >= 0; i--)
                    if (_log[i].IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 || _log[i].IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0)
                        return _log[i].Length > 200 ? _log[i].Substring(0, 200) : _log[i];
            }
            return null;
        }

        // ================================================================================ local WebSocket

        private async void RunSocket(string addr, int gen)
        {
            int attempt = 0;
            while (gen == _gen && !_disposed)
            {
                ClientWebSocket ws = null;
                bool opened = false;
                try
                {
                    ws = new ClientWebSocket();
                    ws.Options.Proxy = null; // loopback only, never through a proxy
                    ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                    using (var cts = new CancellationTokenSource(4000))
                        await ws.ConnectAsync(new Uri("ws://" + addr), cts.Token);
                    if (gen != _gen) { ws.Abort(); ws.Dispose(); return; }
                    _ws = ws;
                    opened = true;
                    attempt = 0;
                    State.Connected = true;
                    Raise();
                    var buf = new byte[32768];
                    var seg = new ArraySegment<byte>(buf);
                    var ms = new MemoryStream();
                    while (ws.State == WebSocketState.Open && gen == _gen)
                    {
                        WebSocketReceiveResult r = await ws.ReceiveAsync(seg, CancellationToken.None);
                        if (gen != _gen) break;
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        ms.Write(buf, 0, r.Count);
                        if (ms.Length > 4 * 1024 * 1024) break; // nothing the player sends is this large
                        if (!r.EndOfMessage) continue;
                        if (r.MessageType == WebSocketMessageType.Text)
                        {
                            string text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                            ms.SetLength(0);
                            OnMessage(text);
                        }
                        else ms.SetLength(0);
                    }
                }
                catch (Exception) { }
                if (ws != null) { try { ws.Abort(); ws.Dispose(); } catch (Exception) { } }
                if (gen != _gen) return;
                if (_ws == ws) _ws = null;
                _outbox.Clear();
                if (opened)
                {
                    State.Connected = false;
                    State.Apply("{\"type\":\"auth_state\",\"logged_in\":false,\"is_active\":false}", DateTime.UtcNow);
                    if (Phase == SpotifyPhase.Ready || Phase == SpotifyPhase.NeedsPairing) SetPhase(SpotifyPhase.Starting, null);
                    else Raise();
                }
                attempt++;
                if (_wsOverride != null && attempt > 40)
                {
                    SetPhase(SpotifyPhase.Failed, "Could not reach the player at " + addr + ".");
                    return;
                }
                await Task.Delay(Math.Min(4000, 250 * attempt));
            }
        }

        private void OnMessage(string text)
        {
            bool wasLoggedIn = State.LoggedIn;
            string type = State.Apply(text, DateTime.UtcNow);
            if (type == null) return;
            if (type == "auth_state")
            {
                if (State.LoggedIn)
                {
                    SetPhase(SpotifyPhase.Ready, null);
                    if (!wasLoggedIn)
                    {
                        Send(SoloistState.Cmd("get_state"));
                        Send(SoloistState.Cmd("get_queue", "limit", 20));
                    }
                    return;
                }
                SetPhase(SpotifyPhase.NeedsPairing, null);
                return;
            }
            if (type == "playback_state" || type == "volume_changed")
            {
                if (State.Volume >= 0) _settings().SpotifyVolume = (int)Math.Round(State.Volume); // saved with the next settings write
            }
            if (type == "track_changed") Send(SoloistState.Cmd("get_queue", "limit", 20));
            Raise();
        }

        private void Send(string json)
        {
            ClientWebSocket ws = _ws;
            if (ws == null || ws.State != WebSocketState.Open) return;
            _outbox.Enqueue(json);
            if (!_sending) Pump();
        }

        private async void Pump()
        {
            _sending = true;
            try
            {
                while (_outbox.Count > 0)
                {
                    ClientWebSocket ws = _ws;
                    if (ws == null || ws.State != WebSocketState.Open) { _outbox.Clear(); break; }
                    byte[] b = Encoding.UTF8.GetBytes(_outbox.Dequeue());
                    await ws.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None);
                }
            }
            catch (Exception) { _outbox.Clear(); }
            _sending = false;
        }

        // ================================================================================ commands

        public bool Ready { get { return Phase == SpotifyPhase.Ready && State.LoggedIn; } }

        public void PlayPause() { Send(SoloistState.Cmd(State.Playing ? "pause" : "play")); }
        /// <summary>The two halves of PlayPause by themselves, for automations: each does nothing when it is already so.</summary>
        public void Pause() { if (State.Playing) Send(SoloistState.Cmd("pause")); }
        public void Resume() { if (!State.Playing) Send(SoloistState.Cmd("play")); }
        public void Next() { Send(SoloistState.Cmd("skip_next")); }
        public void Prev() { Send(SoloistState.Cmd("skip_prev")); }

        public void Seek(double ms)
        {
            if (ms < 0) ms = 0;
            Send(SoloistState.Cmd("seek", "position_ms", (long)ms));
            State.PositionMs = ms;                 // show it at once; the player confirms with a position event
            State.PositionUtc = DateTime.UtcNow;
        }

        public void SetVolume(double percent)
        {
            int v = (int)Math.Round(Math.Max(0, Math.Min(100, percent)));
            Send(SoloistState.Cmd("set_volume", "volume", v));
            State.Volume = v;
        }

        public void SetShuffle(bool on) { Send(SoloistState.Cmd("set_shuffle", "enabled", on)); }
        public void SetRepeat(string mode) { foreach (string c in SoloistState.RepeatCommands(mode)) Send(c); }
        public void Play(string uri) { State.LastError = ""; Send(SoloistState.Cmd("play", "uri", uri)); }
        public void AddToQueue(string uri) { State.LastError = ""; Send(SoloistState.Cmd("add_to_queue", "uri", uri)); }

        // ================================================================================ your key

        /// <summary>
        /// Hands the key to the player's own "setup-api-key" command through standard input. It never appears on a
        /// command line, in a log or in this app's settings.
        /// </summary>
        public async void SaveKey(string key)
        {
            key = (key ?? "").Trim();
            if (key.Length < 8 || key.Length > 4096 || key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                SetPhase(SpotifyPhase.NeedsKey, "That does not look like a key. Copy the whole key from Spotify's page and paste it here.");
                return;
            }
            if (!File.Exists(ExePath)) { SetPhase(SpotifyPhase.NotInstalled, null); return; }
            Abandon();
            SetPhase(SpotifyPhase.Starting, null);
            string exe = ExePath, data = DataDir;
            string err = await Task.Run(() => RunSetupKey(exe, data, key));
            if (_disposed) return;
            if (err != null) { SetPhase(SpotifyPhase.NeedsKey, err); return; }
            _wantRun = true;
            _restarts.Clear();
            Launch();
        }

        private static string RunSetupKey(string exe, string dataDir, string key)
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                var psi = new ProcessStartInfo(exe, "setup-api-key --data-dir " + Quote(dataDir))
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(exe),
                };
                using (Process p = Process.Start(psi))
                {
                    Task<string> so = p.StandardOutput.ReadToEndAsync(), se = p.StandardError.ReadToEndAsync();
                    p.StandardInput.WriteLine(key);
                    p.StandardInput.Close();
                    if (!p.WaitForExit(15000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        return "Saving the key took too long. Try again.";
                    }
                    if (p.ExitCode == 0) return null;
                    string msg = (se.Wait(2000) ? se.Result : "") + "\n" + (so.Wait(2000) ? so.Result : "");
                    foreach (string line in msg.Split('\n'))
                    {
                        string t = Stamp.Replace(line, "").Trim();
                        if (t.Length > 0) return t.Length > 200 ? t.Substring(0, 200) : t;
                    }
                    return "Spotify's player did not accept the key.";
                }
            }
            catch (Exception ex) { return "Could not save the key: " + ex.Message; }
        }

        /// <summary>Removes the saved key and sign-in (the player's whole data folder), e.g. to use another account.</summary>
        public void Forget()
        {
            _wantRun = false;
            Abandon();
            try { if (Directory.Exists(DataDir)) Directory.Delete(DataDir, true); } catch (Exception) { }
            SetPhase(File.Exists(ExePath) ? SpotifyPhase.NeedsKey : SpotifyPhase.NotInstalled, null);
        }

        // ================================================================================ install / update (from Spotify only)

        public async void Install()
        {
            if (_installing || _disposed || _wsOverride != null) return;
            _installing = true;
            bool resume = _wantRun || Phase == SpotifyPhase.NotInstalled || Phase == SpotifyPhase.Failed;
            Abandon();
            SetPhase(SpotifyPhase.Installing, null);
            string root = _root, bin = BinDir;
            string err = await Task.Run(() => DoInstall(root, bin));
            _installing = false;
            if (_disposed) return;
            if (err != null)
            {
                SetPhase(File.Exists(ExePath) ? SpotifyPhase.Failed : SpotifyPhase.NotInstalled, err);
                return;
            }
            if (resume) { _wantRun = true; _restarts.Clear(); Launch(); }
            else SetPhase(SpotifyPhase.Off, null);
        }

        private static string DoInstall(string root, string bin)
        {
            string tmp = Path.Combine(root, "download");
            try
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                Directory.CreateDirectory(tmp);
                string zip = Path.Combine(tmp, "soloist.zip");
                if (!Http.Download(DownloadUrl, zip, 60000, 300L * 1024 * 1024))
                    return "The download from Spotify did not work. Check the internet connection and try again.";
                string stage = Path.Combine(tmp, "x");
                Directory.CreateDirectory(stage);
                string stageFull = Path.GetFullPath(stage).TrimEnd('\\') + "\\";
                using (var fs = new FileStream(zip, FileMode.Open, FileAccess.Read))
                using (var za = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    long total = 0;
                    foreach (ZipArchiveEntry e in za.Entries)
                    {
                        if (string.IsNullOrEmpty(e.Name)) continue; // a folder
                        string target = Path.GetFullPath(Path.Combine(stage, e.FullName));
                        if (!target.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase)) return "Spotify's download had an unexpected layout, so it was not installed.";
                        total += e.Length;
                        if (total > 600L * 1024 * 1024) return "Spotify's download was unexpectedly large, so it was not installed.";
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        using (Stream src = e.Open())
                        using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                            src.CopyTo(dst);
                    }
                }
                string exe = Directory.GetFiles(stage, "soloist.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (exe == null) return "Spotify's download did not contain the player.";
                if (!Authenticode.IsSignedBy(exe, "Spotify AB"))
                    return "The downloaded player is not signed by Spotify, so it was not installed.";
                string old = bin + ".old";
                if (Directory.Exists(old)) Directory.Delete(old, true);
                if (Directory.Exists(bin)) Directory.Move(bin, old);
                try { Directory.Move(Path.GetDirectoryName(exe), bin); }
                catch (Exception)
                {
                    if (!Directory.Exists(bin) && Directory.Exists(old)) Directory.Move(old, bin); // put the previous one back
                    throw;
                }
                try { if (Directory.Exists(old)) Directory.Delete(old, true); } catch (Exception) { }
                return null;
            }
            catch (Exception ex) { return "Could not install Spotify's player: " + ex.Message; }
            finally
            {
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception) { }
            }
        }

        /// <summary>Called now and then while idle: refresh the player before Spotify's 90-day limit stops it.</summary>
        public void UpdateIfDue()
        {
            if (_updateTried || _installing || _wsOverride != null || ExpiresInDays < 0 || ExpiresInDays > 14) return;
            if (State.Playing) return; // never interrupt music for it
            _updateTried = true;
            Install();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _wantRun = false;
            Abandon();
        }
    }

    /// <summary>Ties helper processes to this app: if Forest Focus ends for any reason, Windows ends them too.</summary>
    internal static class ChildJob
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters { public ulong A, B, C, D, E, F; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr attrs, string name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        private static IntPtr _job;
        private static readonly object Gate = new object();

        public static void Add(Process p)
        {
            try
            {
                lock (Gate)
                {
                    if (_job == IntPtr.Zero)
                    {
                        IntPtr job = CreateJobObject(IntPtr.Zero, null);
                        if (job == IntPtr.Zero) return;
                        var info = new ExtendedLimits();
                        info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                        int len = Marshal.SizeOf(typeof(ExtendedLimits));
                        IntPtr mem = Marshal.AllocHGlobal(len);
                        try
                        {
                            Marshal.StructureToPtr(info, mem, false);
                            if (!SetInformationJobObject(job, 9, mem, (uint)len)) return; // 9 = JobObjectExtendedLimitInformation
                        }
                        finally { Marshal.FreeHGlobal(mem); }
                        _job = job; // kept open for the life of the app on purpose
                    }
                    AssignProcessToJobObject(_job, p.Handle);
                }
            }
            catch (Exception) { }
        }
    }

    /// <summary>Checks a downloaded program's digital signature with Windows itself, and who signed it.</summary>
    internal static class Authenticode
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfoW
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile, pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData, pSIPClientData;
            public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData, pwszURLReference;
            public uint dwProvFlags, dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref TrustData data);

        private static bool Verify(string path)
        {
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var fi = new FileInfoW { cbStruct = (uint)Marshal.SizeOf(typeof(FileInfoW)), pcwszFilePath = path };
            IntPtr pfi = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfoW)));
            try
            {
                Marshal.StructureToPtr(fi, pfi, false);
                var td = new TrustData
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(TrustData)),
                    dwUIChoice = 2,          // no UI
                    fdwRevocationChecks = 0,
                    dwUnionChoice = 1,       // a file
                    pFile = pfi,
                    dwStateAction = 1,       // verify
                    dwProvFlags = 0x1000,    // revocation from cache only: never stalls on the network
                };
                int r = WinVerifyTrust(new IntPtr(-1), ref action, ref td);
                td.dwStateAction = 2;        // close
                WinVerifyTrust(new IntPtr(-1), ref action, ref td);
                return r == 0;
            }
            catch (Exception) { return false; }
            finally
            {
                Marshal.DestroyStructure(pfi, typeof(FileInfoW));
                Marshal.FreeHGlobal(pfi);
            }
        }

        /// <summary>True only if Windows accepts the file's signature AND the signer's organisation is the given one.</summary>
        public static bool IsSignedBy(string path, string organisation)
        {
            try
            {
                if (!Verify(path)) return false;
                using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                {
                    string subject = cert.Subject ?? "";
                    foreach (string part in subject.Split(','))
                    {
                        string t = part.Trim();
                        if (string.Equals(t, "O=" + organisation, StringComparison.OrdinalIgnoreCase) || string.Equals(t, "O=\"" + organisation + "\"", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    return false;
                }
            }
            catch (Exception) { return false; }
        }
    }
}
