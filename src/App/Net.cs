using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace ForestFocus.App
{
    /// <summary>
    /// The few web requests the app makes (album covers, lyrics, link titles, the Spotify player download).
    /// HTTPS only, a generic client name, bounded size and time, and never any personal details.
    /// </summary>
    internal static class Http
    {
        public const string Agent = "DesktopMusicWidget/2.0 (Windows)";

        public static bool IsHttps(string url)
        {
            Uri u;
            return !string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == Uri.UriSchemeHttps;
        }

        /// <summary>Blocking GET (call from a background task). Returns null on any failure; status is 0 when no reply came.</summary>
        public static byte[] GetBytes(string url, int timeoutMs, int maxBytes, out int status)
        {
            status = 0;
            if (!IsHttps(url)) return null;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = Agent;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = true;
                req.MaximumAutomaticRedirections = 4;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    status = (int)resp.StatusCode;
                    if (resp.ResponseUri == null || resp.ResponseUri.Scheme != Uri.UriSchemeHttps) return null; // never follow a downgrade
                    if (resp.ContentLength > maxBytes) return null;
                    using (var ms = new MemoryStream())
                    {
                        var buf = new byte[16384];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (ms.Length + n > maxBytes) return null;
                            ms.Write(buf, 0, n);
                        }
                        return ms.ToArray();
                    }
                }
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null) { status = (int)r.StatusCode; r.Close(); }
                return null;
            }
            catch (Exception) { return null; }
        }

        public static string GetString(string url, int timeoutMs, int maxBytes, out int status)
        {
            byte[] b = GetBytes(url, timeoutMs, maxBytes, out status);
            if (b == null) return null;
            try { return Encoding.UTF8.GetString(b); } catch (Exception) { return null; }
        }

        public static Task<byte[]> GetBytesAsync(string url, int timeoutMs, int maxBytes)
        {
            return Task.Run(() => { int st; return GetBytes(url, timeoutMs, maxBytes, out st); });
        }

        /// <summary>Streams a larger download to a file (used for the Spotify player). Returns false on any failure.</summary>
        public static bool Download(string url, string path, int timeoutMs, long maxBytes)
        {
            if (!IsHttps(url)) return false;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = Agent;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = true;
                req.MaximumAutomaticRedirections = 4;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    if (resp.StatusCode != HttpStatusCode.OK) return false;
                    if (resp.ResponseUri == null || resp.ResponseUri.Scheme != Uri.UriSchemeHttps) return false;
                    if (resp.ContentLength > maxBytes) return false;
                    using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buf = new byte[65536];
                        long total = 0;
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > maxBytes) return false;
                            fs.Write(buf, 0, n);
                        }
                        return total > 0;
                    }
                }
            }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Remembers the last few downloaded album covers so switching back and forth does not download again.</summary>
    internal sealed class CoverCache
    {
        private readonly Dictionary<string, byte[]> _map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly LinkedList<string> _order = new LinkedList<string>();
        private readonly HashSet<string> _loading = new HashSet<string>(StringComparer.Ordinal);
        private const int Max = 16;

        /// <summary>UI thread. Returns the picture if it is already here; otherwise starts loading and calls back once.</summary>
        public byte[] Get(string url, Action<string, byte[]> loaded)
        {
            if (!Http.IsHttps(url)) return null;
            byte[] have;
            if (_map.TryGetValue(url, out have)) return have;
            if (_loading.Contains(url)) return null;
            _loading.Add(url);
            Fetch(url, loaded);
            return null;
        }

        private async void Fetch(string url, Action<string, byte[]> loaded)
        {
            byte[] bytes = null;
            try { bytes = await Http.GetBytesAsync(url, 8000, 3 * 1024 * 1024); } catch (Exception) { }
            _loading.Remove(url);
            if (bytes == null || bytes.Length == 0) return;
            _map[url] = bytes;
            _order.AddLast(url);
            while (_order.Count > Max) { _map.Remove(_order.First.Value); _order.RemoveFirst(); }
            try { if (loaded != null) loaded(url, bytes); } catch (Exception) { }
        }
    }
}
