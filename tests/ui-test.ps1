# Automated UI checks for Forest Focus on the REAL monitors of this PC, using a throw-away data folder
# (your real statistics and settings are never touched).
#  * one compact island per active display: 32-42 x 22-28 physical px, window == visible capsule, at the top
#  * beside HeyClicky's island (8-12 px gap, tops aligned, no overlap); clear of its notch / top centre elsewhere
#  * clicks 5 px outside every capsule reach a probe window placed directly BENEATH the island in z-order
#    (proves there is no invisible input-blocking area around it - browser tabs stay clickable)
#  * all visible islands bloom into the break card together, then collapse again; ONE sound per event
#  * real mouse clicks (only on the app's own windows or the test's own probe window; cursor restored):
#    left-click opens that display's dashboard, click outside collapses it, Pause/Resume sync across displays,
#    Eye break now, Skip, Reset, End session
#  * drag to a custom spot, position persists across a restart, right-click returns home without touching the
#    timer or any other display; optional edge-peek tucks into the top edge and pops out on hover
#  * a background watcher samples the foreground window every 50 ms for the WHOLE run and fails if
#    Forest Focus ever holds keyboard focus
#  * single instance, graceful exit, saved statistics, idle CPU / memory, no logged errors
param([string]$OutDir = (Join-Path $PSScriptRoot '..\obj\uitest'))
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path (Join-Path $PSScriptRoot '..\dist\ForestFocus.exe')).Path
if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$data = Join-Path $OutDir 'data'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing @"
using System; using System.Runtime.InteropServices; using System.Text; using System.Collections.Generic; using System.Threading;
public static class U {
  [DllImport("user32.dll")] public static extern IntPtr SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint f);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
  public static List<IntPtr> Islands(uint pid, bool visibleOnly) {
    var l = new List<IntPtr>();
    EnumWindows((h,x)=>{ uint p; GetWindowThreadProcessId(h,out p); if(p==pid && (!visibleOnly || IsWindowVisible(h))){ var sb=new StringBuilder(256); GetWindowText(h,sb,256); if(sb.ToString().StartsWith("Forest Focus|")) l.Add(h); } return true; }, IntPtr.Zero);
    return l; }
  public static string Title(IntPtr h){ var sb=new StringBuilder(256); GetWindowText(h,sb,256); return sb.ToString(); }
  public static uint OwnerPidAt(int x, int y) { var p = new POINT { X = x, Y = y }; IntPtr h = GetAncestor(WindowFromPoint(p), 2); uint pid; GetWindowThreadProcessId(h, out pid); return pid; }
  public static volatile string Step = "";
  public static System.Collections.Concurrent.ConcurrentQueue<string> Hits = new System.Collections.Concurrent.ConcurrentQueue<string>();
  public static volatile bool Run; public static int Samples;
  public static void StartWatch() { Run = true; var t = new Thread(() => { while (Run) { IntPtr f = GetForegroundWindow(); uint p; GetWindowThreadProcessId(f, out p);
      try { if (p != 0 && System.Diagnostics.Process.GetProcessById((int)p).ProcessName == "ForestFocus") Hits.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " during [" + Step + "]"); } catch {}
      Interlocked.Increment(ref Samples); Thread.Sleep(50); } }); t.IsBackground = true; t.Start(); }
}
// A tiny window owned by THIS test that stands in for "a browser tab": it is placed right next to an island and
// directly beneath it in z-order, so a click only reaches it if the island's window does not cover that point.
public static class Probe {
  static System.Windows.Forms.Form _f; public static int Clicks;
  public static IntPtr Handle;
  public static void Start() {
    var ready = new ManualResetEvent(false);
    var t = new Thread(() => {
      U.SetThreadDpiAwarenessContext(new IntPtr(-4));
      _f = new System.Windows.Forms.Form { FormBorderStyle = System.Windows.Forms.FormBorderStyle.None, ShowInTaskbar = false, TopMost = true,
        StartPosition = System.Windows.Forms.FormStartPosition.Manual, BackColor = System.Drawing.Color.FromArgb(220, 60, 60), Location = new System.Drawing.Point(-32000, -32000), Size = new System.Drawing.Size(8, 8), Text = "ff-probe" };
      _f.MouseDown += (s, e) => Interlocked.Increment(ref Clicks);
      _f.Load += (s, e) => { Handle = _f.Handle; ready.Set(); };
      System.Windows.Forms.Application.Run(_f);
    });
    t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); ready.WaitOne(5000);
  }
  public static void Place(int x, int y, int w, int h, IntPtr below) {
    _f.Invoke(new Action(() => U.SetWindowPos(_f.Handle, below == IntPtr.Zero ? new IntPtr(-1) : below, x, y, w, h, 0x10 | 0x40)));
  }
  public static void Away() { _f.Invoke(new Action(() => U.SetWindowPos(_f.Handle, IntPtr.Zero, -32000, -32000, 8, 8, 0x10 | 0x4))); }
  public static void Stop() { try { _f.Invoke(new Action(() => _f.Close())); } catch {} }
}
"@
[void][U]::SetProcessDpiAwarenessContext([IntPtr](-4))
[void][U]::SetThreadDpiAwarenessContext([IntPtr](-4))   # real pixels on every monitor

$results = New-Object System.Collections.Generic.List[object]
function Check($name, [bool]$ok, $detail = '') { $results.Add([pscustomobject]@{ Test = $name; Result = $(if ($ok) { 'PASS' } else { 'FAIL' }); Detail = $detail }) }
function Rect($h) { $r = New-Object U+RECT; [void][U]::GetWindowRect($h, [ref]$r); $r }
function RectStr($r) { "($($r.L),$($r.T),$($r.R),$($r.B))" }
function Scale($h) { [U]::GetDpiForWindow($h) / 96.0 }
function DisplayOf($h) { if ([U]::Title($h) -match 'display=(.+)$') { $Matches[1] } else { '' } }
function Mode($h) { if ([U]::Title($h) -match 'mode=(\w+)') { $Matches[1] } else { '' } }
function Shot($h, $name, $padDip = 12) {
    $r = Rect $h; $w = $r.R - $r.L; $hh = $r.B - $r.T; if ($w -le 0 -or $hh -le 0) { return }
    $pad = [int]($padDip * (Scale $h))
    $bmp = New-Object System.Drawing.Bitmap ($w + 2 * $pad), ($hh + 2 * $pad)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.L - $pad, $r.T - $pad, 0, 0, $bmp.Size)
    $bmp.Save((Join-Path $OutDir "$name.png")); $g.Dispose(); $bmp.Dispose()
}
function ShotRect($l, $t, $r, $b, $name) {
    $bmp = New-Object System.Drawing.Bitmap ($r - $l), ($b - $t)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($l, $t, 0, 0, $bmp.Size)
    $bmp.Save((Join-Path $OutDir "$name.png")); $g.Dispose(); $bmp.Dispose()
}
function WaitAll($hs, $mode, $sec) { $sw = [Diagnostics.Stopwatch]::StartNew(); while ($sw.Elapsed.TotalSeconds -lt $sec) { if (@($hs | Where-Object { (Mode $_) -ne $mode }).Count -eq 0) { return $sw.Elapsed.TotalMilliseconds }; Start-Sleep -Milliseconds 20 }; -1 }
function WaitMode($h, $mode, $sec) { (WaitAll @($h) $mode $sec) -ge 0 }
function Launch([string[]]$extra) { Start-Process $exe -ArgumentList (@("--data-dir=`"$data`"") + $extra) -PassThru }
function ClickAt($x, $y) { [void][U]::SetCursorPos([int]$x, [int]$y); Start-Sleep -Milliseconds 150; [U]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 70; [U]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero) }
function RightClickAt($x, $y) { [void][U]::SetCursorPos([int]$x, [int]$y); Start-Sleep -Milliseconds 150; [U]::mouse_event(8, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 70; [U]::mouse_event(0x10, 0, 0, 0, [IntPtr]::Zero) }
function ClickCenter($h) { $r = Rect $h; ClickAt (($r.L + $r.R) / 2) (($r.T + $r.B) / 2) }
function DragBy($h, $dx, $dy) {
    $r = Rect $h; $x = [int](($r.L + $r.R) / 2); $y = [int](($r.T + $r.B) / 2)
    [void][U]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 150
    [U]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 80
    for ($k = 1; $k -le 12; $k++) { [void][U]::SetCursorPos([int]($x + $dx * $k / 12), [int]($y + $dy * $k / 12)); Start-Sleep -Milliseconds 30 }
    Start-Sleep -Milliseconds 80; [U]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 500
}
function ClickName($h, $name) {
    # Finds the control via UI Automation (read-only) and clicks it with the real mouse, only inside our own window.
    $ae = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    $el = $ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name))
    if (-not $el -or $el.Current.IsOffscreen) { return $false }
    $b = $el.Current.BoundingRectangle; $w = Rect $h
    $cx = $b.X + $b.Width / 2; $cy = $b.Y + $b.Height / 2
    if ($b.IsEmpty -or $cx -lt $w.L -or $cx -gt $w.R -or $cy -lt $w.T -or $cy -gt $w.B) { return $false }
    [U]::Step = "click $name"; ClickAt $cx $cy; Start-Sleep -Milliseconds 700; $true
}
function Sounds() { $f = Join-Path $data 'sounds.log'; if (Test-Path $f) { @(Get-Content $f) } else { @() } }
function Diag() { Get-Content (Join-Path $data 'displays.txt') -Raw }
function IslandRect($diag) { if ($diag -match 'HeyClicky island at \((-?\d+),(-?\d+),(-?\d+),(-?\d+)\)') { @([int]$Matches[1], [int]$Matches[2], [int]$Matches[3], [int]$Matches[4]) } else { $null } }
function NotchRect($diag) { if ($diag -match 'notch window \((-?\d+),(-?\d+),(-?\d+),(-?\d+)\)') { @([int]$Matches[1], [int]$Matches[2], [int]$Matches[3], [int]$Matches[4]) } else { $null } }
function OnScreen($scr, $rect) { $rect -and $scr -and $rect[0] -ge $scr.Bounds.Left -and $rect[2] -le $scr.Bounds.Right -and $rect[1] -ge $scr.Bounds.Top -and $rect[1] -lt $scr.Bounds.Bottom }

$screens = [System.Windows.Forms.Screen]::AllScreens
# Test profile only: keep every island visible even if a fullscreen app is open on a display, so the
# multi-display synchronisation can be observed on all real monitors. (Default for real use stays ON.)
New-Item -ItemType Directory -Force $data | Out-Null
Set-Content -Path (Join-Path $data 'settings.json') -Value '{"QuietInFullscreen":false}' -Encoding ASCII
$cursor = New-Object U+POINT; [void][U]::GetCursorPos([ref]$cursor)
[U]::StartWatch()
[Probe]::Start()
$p = $null; $p3 = $null; $p4 = $null; $p5 = $null
try {
    # =============================================================== A. accelerated 8 s work / 4 s break, all displays
    [U]::Step = 'launch'
    $p = Launch @('--work-seconds=8', '--break-seconds=4', '--autostart')
    Start-Sleep -Seconds 4
    $all = [U]::Islands([uint32]$p.Id, $false)
    $vis = [U]::Islands([uint32]$p.Id, $true)
    Check "One island per active display (REAL monitors: $($screens.Count))" ($all.Count -eq $screens.Count) ("islands={0} visible={1}; " -f $all.Count, $vis.Count + (($all | ForEach-Object { (DisplayOf $_) + $(if ([U]::IsWindowVisible($_)) { '' } else { ' (hidden: fullscreen app there)' }) }) -join ', '))
    $diag = Diag; $island = IslandRect $diag; $notch = NotchRect $diag
    $i = 1
    foreach ($h in $vis) {
        $ex = [U]::GetWindowLong($h, -20); $r = Rect $h; $s = Scale $h; $dn = DisplayOf $h
        $scr = $screens | Where-Object { $_.DeviceName -eq $dn }
        $w = $r.R - $r.L; $hh = $r.B - $r.T
        Check "[$dn] no-activate + tool window" ((($ex -band 0x08000000) -ne 0) -and (($ex -band 0x80) -ne 0)) ('exstyle=0x{0:X}' -f $ex)
        Check "[$dn] compact capsule 32-42 x 22-28 physical px (window == capsule)" ($w -ge 32 -and $w -le 42 -and $hh -ge 22 -and $hh -le 28) ("{0}x{1} px @ {2:0}%  window={3}" -f $w, $hh, ($s * 100), (RectStr $r))
        Check "[$dn] inside its display, at the top" ($scr -and $r.L -ge $scr.Bounds.Left -and $r.R -le $scr.Bounds.Right -and ($r.T - $scr.Bounds.Top) -le 20 * $s) ("display={0}" -f $scr.Bounds)
        if (OnScreen $scr $island) {
            $gap = $r.L - $island[2]
            Check "[$dn] directly right of HeyClicky's island (8-12 px)" ($gap -ge 8 -and $gap -le 12) "gap=${gap}px  HeyClicky island=($($island -join ',')) $($island[2]-$island[0])x$($island[3]-$island[1]) px"
            Check "[$dn] tops aligned with HeyClicky" ([Math]::Abs($r.T - $island[1]) -le 1) "ours=$($r.T) HeyClicky=$($island[1])"
            Check "[$dn] never overlaps HeyClicky" (-not ($r.L -lt $island[2] -and $r.R -gt $island[0] -and $r.T -lt $island[3] -and $r.B -gt $island[1]))
            ShotRect ($island[0] - 30) ($island[1] - 10) ($r.R + 40) ($r.B + 12) "0-beside-heyclicky"
        } elseif ($notch -and $scr -and $scr.Bounds.Contains([int](($notch[0] + $notch[2]) / 2), [int]($notch[1] + 2))) {
            Check "[$dn] HeyClicky here but its island is not visible: safe spot clear of its notch area" ($r.L -ge $notch[2]) "left=$($r.L) notch right=$($notch[2])"
        } elseif ($scr) {
            Check "[$dn] standalone island at top centre" ([Math]::Abs(($r.L + $r.R) / 2 - ($scr.Bounds.Left + $scr.Bounds.Right) / 2) -le 2) ''
        }
        Shot $h "1-pill-$i" 30; $i++
    }
    $hc = ($diag -split "`n" | Where-Object { $_ -match 'HeyClicky' }) -join ' '
    $results.Add([pscustomobject]@{ Test = 'HeyClicky island detection (info)'; Result = $(if ($island) { 'PASS' } else { 'INFO' }); Detail = $hc })

    [U]::Step = 'accelerated cycles'
    $ms = WaitAll $vis 'Card' 15
    Check 'Every visible island expands into the eye-break countdown together' ($ms -ge 0) ("all in Card {0:0} ms after the first check" -f $ms)
    Start-Sleep -Milliseconds 600
    $i = 1; foreach ($h in $vis) { Shot $h "2-break-$i"; $i++ }
    $ms = WaitAll $vis 'Pill' 12
    Check 'After the break every island collapses back to the compact capsule' ($ms -ge 0) ("{0:0} ms" -f $ms)
    $phases = New-Object System.Collections.Generic.List[string]; $sw = [Diagnostics.Stopwatch]::StartNew(); $last = ''
    while ($sw.Elapsed.TotalSeconds -lt 26) { $t = [U]::Title($vis[0]); if ($t -match 'phase=(\w+)') { if ($Matches[1] -ne $last) { $last = $Matches[1]; $phases.Add($last) } }; Start-Sleep -Milliseconds 40 }
    Check 'Work -> break -> work repeats automatically' (@($phases | Where-Object { $_ -eq 'Break' }).Count -ge 2) ($phases -join ' > ')
    $snd = Sounds
    $nStart = @($snd | Where-Object { $_ -match 'IntervalComplete' }).Count
    $nDone = @($snd | Where-Object { $_ -match 'BreakComplete|HourMilestone' }).Count
    Check "ONE break chime per break, not one per display ($($vis.Count) islands)" ($nStart -ge 3 -and [Math]::Abs($nStart - $nDone) -le 1) ("break-start sounds={0}, completion sounds={1}" -f $nStart, $nDone)
    $stamps = $snd | ForEach-Object { ($_ -split ' ')[0] }
    Check 'No two sounds ever played at the same moment' (($stamps | Group-Object | Where-Object Count -gt 1).Count -eq 0)

    [U]::Step = 'single instance'
    WaitAll $vis 'Pill' 12 | Out-Null
    $p2 = Launch @()
    Check 'Second launch exits immediately (single instance)' ($p2.WaitForExit(5000) -and $p2.ExitCode -eq 0)
    Start-Sleep -Milliseconds 800
    $dashes = @([U]::Islands([uint32]$p.Id, $false) | Where-Object { (Mode $_) -eq 'Dash' }).Count
    Check 'Second launch opens ONE dashboard (on the display under the mouse)' ($dashes -eq 1) "dashboards open: $dashes"

    [U]::Step = 'exit A'
    (Launch @('--exit')).WaitForExit(5000) | Out-Null
    Check 'Graceful exit via --exit' ($p.WaitForExit(6000))
    $stats = Get-Content (Join-Path $data 'stats.json') -Raw | ConvertFrom-Json
    Check 'Session saved once (shared engine - not per display)' (@($stats.Sessions).Count -eq 1 -and @($stats.Sessions | Where-Object { $_.Open }).Count -eq 0) "sessions=$(@($stats.Sessions).Count)"

    # =============================================================== B. normal 20-minute instance, real input
    [U]::Step = 'idle cost'
    $p3 = Launch @('--autostart')
    Start-Sleep -Seconds 4
    $vis = [U]::Islands([uint32]$p3.Id, $true)
    # wait until the island on HeyClicky's display has settled beside HeyClicky (detection retries every 3 s at first)
    $sw = [Diagnostics.Stopwatch]::StartNew(); $settleMs = -1
    while ($island -and $sw.Elapsed.TotalSeconds -lt 25) {
        $hcIsl = $null
        foreach ($cand in $vis) { $dnc = DisplayOf $cand; $sc = $screens | Where-Object { $_.DeviceName -eq $dnc }; if (OnScreen $sc $island) { $hcIsl = $cand; break } }
        if (-not $hcIsl) { break }
        $rr = Rect $hcIsl; if (($rr.L - $island[2]) -ge 8 -and ($rr.L - $island[2]) -le 12) { $settleMs = $sw.Elapsed.TotalMilliseconds; break }
        Start-Sleep -Milliseconds 200
    }
    if ($island) { Check 'After a restart the island settles beside HeyClicky quickly' ($settleMs -ge 0 -and $settleMs -lt 8000) ("{0:0} ms after the 4 s start-up wait" -f $settleMs) }
    $homeRects = @{}; foreach ($h in $vis) { $homeRects[[string]$h] = Rect $h }
    $p3.Refresh(); $c0 = $p3.TotalProcessorTime; $t0 = Get-Date
    Start-Sleep -Seconds 20
    $p3.Refresh(); $c1 = $p3.TotalProcessorTime; $el = ((Get-Date) - $t0).TotalSeconds
    $pct = 100 * ($c1 - $c0).TotalSeconds / $el / [Environment]::ProcessorCount
    Check "Collapsed CPU with $($vis.Count) visible islands (< 0.5% of the machine)" ($pct -lt 0.5) ("{0:0.000}% avg over {1:0}s" -f $pct, $el)
    Check 'Memory is modest (< 160 MB working set)' (($p3.WorkingSet64 / 1MB) -lt 160) ("{0:0.0} MB" -f ($p3.WorkingSet64 / 1MB))

    [U]::Step = 'clicks next to the islands'
    # "Browser tabs remain clickable": 5 px outside each capsule, a probe window sits BENEATH the island in z-order.
    foreach ($h in $vis) {
        $r = Rect $h; $dn = DisplayOf $h; $s = Scale $h; $cy = [int](($r.T + $r.B) / 2); $cx = [int](($r.L + $r.R) / 2)
        $spots = @(@{ n = 'right'; x = $r.R + 5; y = $cy }, @{ n = 'below'; x = $cx; y = $r.B + 5 })
        $scr = $screens | Where-Object { $_.DeviceName -eq $dn }
        if (-not (OnScreen $scr $island)) { $spots += @{ n = 'left'; x = $r.L - 6; y = $cy } } # never click into HeyClicky's side
        foreach ($sp in $spots) {
            $ownerPid = [U]::OwnerPidAt($sp.x, $sp.y)
            Check "[$dn] point 5 px $($sp.n) of the island does not belong to Forest Focus" ($ownerPid -ne [uint32]$p3.Id) "pid at point=$ownerPid"
            if ($notch -and $sp.x -ge $notch[0] -and $sp.x -lt $notch[2] -and $sp.y -ge $notch[1] -and $sp.y -lt $notch[3]) {
                # Inside HeyClicky's notch window: never click there (it could trigger HeyClicky). Inspection only.
                $results.Add([pscustomobject]@{ Test = "[$dn] click $($sp.n) of the island"; Result = 'INFO'; Detail = 'skipped: inside HeyClicky''s notch area (only inspected, never clicked)' })
                continue
            }
            [Probe]::Place($sp.x - 3, $sp.y - 3, 7, 7, $h)
            $before = [Probe]::Clicks
            [U]::Step = "probe click $($sp.n) of island $dn"
            ClickAt $sp.x $sp.y; Start-Sleep -Milliseconds 250
            Check "[$dn] a click 5 px $($sp.n) of the island reaches the window underneath" ([Probe]::Clicks -eq $before + 1) "probe clicks $before -> $([Probe]::Clicks)"
            [Probe]::Away()
        }
    }

    [U]::Step = 'left-click opens dashboard'
    # Interactive tests run on a display WITHOUT HeyClicky, so no test click can ever land near HeyClicky.
    $second = $null
    foreach ($cand in $vis) {
        $dnc = DisplayOf $cand; $sc = $screens | Where-Object { $_.DeviceName -eq $dnc }
        $hasHc = $notch -and $sc -and $sc.Bounds.Contains([int](($notch[0] + $notch[2]) / 2), [int]($notch[1] + 2))
        if (-not $hasHc -and (-not $second -or $sc.Primary)) { $second = $cand }
    }
    if (-not $second) { $second = $vis[0] }
    $others = @($vis | Where-Object { $_ -ne $second })
    ClickCenter $second
    Check "Left-click on the compact island ($(DisplayOf $second)) opens ITS dashboard" (WaitMode $second 'Dash' 3)
    Check 'Other displays stay collapsed (independent expansion)' (@($others | Where-Object { (Mode $_) -ne 'Pill' }).Count -eq 0)
    Start-Sleep -Milliseconds 800; Shot $second '4-dash-pomodoro'
    $dr = Rect $second; $scr = $screens | Where-Object { $_.DeviceName -eq (DisplayOf $second) }
    $ox = [int][Math]::Min($scr.Bounds.Right - 40, $dr.R + 60); $oy = [int][Math]::Min($scr.Bounds.Bottom - 120, $dr.B + 60)
    if ($notch -and $ox -ge $notch[0] -and $ox -lt $notch[2] -and $oy -ge $notch[1] -and $oy -lt $notch[3]) { $ox = [int][Math]::Min($scr.Bounds.Right - 20, $notch[2] + 30) }
    if ($notch -and $ox -ge $notch[0] -and $ox -lt $notch[2] -and $oy -ge $notch[1] -and $oy -lt $notch[3]) { $oy = $notch[3] + 30 }
    [Probe]::Place($ox - 4, $oy - 4, 9, 9, [IntPtr]::Zero)
    [U]::Step = 'click outside'
    ClickAt $ox $oy; Start-Sleep -Milliseconds 200
    [Probe]::Away()
    Check 'Clicking outside collapses the dashboard' (WaitMode $second 'Pill' 3) "clicked the test's own window at ($ox,$oy)"
    Start-Sleep -Milliseconds 600
    $rr = Rect $second; $hr = $homeRects[[string]$second]
    Check 'After collapsing, the window shrinks back to exactly the capsule' ($rr.L -eq $hr.L -and $rr.T -eq $hr.T -and $rr.R -eq $hr.R -and $rr.B -eq $hr.B) "now $(RectStr $rr) home $(RectStr $hr)"

    ClickCenter $second; [void](WaitMode $second 'Dash' 3); Start-Sleep -Milliseconds 600
    $n = 5
    foreach ($tab in 'Today', 'Progress', 'Settings') { $ok = ClickName $second $tab; Check "Tab '$tab' by click" $ok; Start-Sleep -Milliseconds 300; Shot $second "$n-dash-$($tab.ToLower())"; $n++ }
    [void](ClickName $second 'Focus')
    Check "Pause on $(DisplayOf $second) -> every island shows Paused" ((ClickName $second 'Pause') -and @($vis | Where-Object { [U]::Title($_) -notmatch 'paused' }).Count -eq 0) (($vis | ForEach-Object { [U]::Title($_) }) -join ' / ')
    Check 'Resume -> every island running again' ((ClickName $second 'Resume') -and @($vis | Where-Object { [U]::Title($_) -match 'paused' }).Count -eq 0)
    $before = (Sounds).Count
    Check 'Eye break now -> every island shows the 20-second countdown' ((ClickName $second 'Eye break now') -and (WaitAll $vis 'Card' 2) -ge 0)
    Start-Sleep -Milliseconds 700
    $i = 1; foreach ($h in $vis) { Shot $h "9-break-card-$i"; $i++ }
    Check 'Exactly one chime for that break' (((Sounds).Count - $before) -eq 1) ((Sounds) | Select-Object -Last 2)
    Check 'Skip on the card -> each island returns to its own state' ((ClickName $second 'Skip this eye break') -and (WaitMode $second 'Dash' 3) -and @($others | Where-Object { (Mode $_) -ne 'Pill' }).Count -eq 0)
    Check 'Collapse button folds back to the capsule' ((ClickName $second 'Collapse') -and (WaitMode $second 'Pill' 3))
    Start-Sleep -Milliseconds 600

    [U]::Step = 'drag'
    $titleBefore = [U]::Title($second) -replace 'mode=\w+\|', ''
    $otherRects = @{}; foreach ($h in $others) { $otherRects[[string]$h] = Rect $h }
    DragBy $second 160 70
    $dragged = Rect $second
    Check 'Drag moves the island to a custom spot' (($dragged.L - $homeRects[[string]$second].L) -gt 100 -and ($dragged.T - $homeRects[[string]$second].T) -gt 30) "home $(RectStr $homeRects[[string]$second]) -> $(RectStr $dragged)"
    Check 'A drag is not treated as a click (no dashboard)' ((Mode $second) -eq 'Pill')
    Check 'Dragging one island never moves the others' (@($others | Where-Object { $o = Rect $_; $q = $otherRects[[string]$_]; $o.L -ne $q.L -or $o.T -ne $q.T }).Count -eq 0)
    Shot $second '12-dragged' 30
    $set = Get-Content (Join-Path $data 'settings.json') -Raw | ConvertFrom-Json
    Check 'Custom position saved per display' (@($set.Displays.PSObject.Properties | Where-Object { $_.Value.Custom }).Count -eq 1)

    [U]::Step = 'restart keeps position'
    $secondDisplay = DisplayOf $second
    (Launch @('--exit')).WaitForExit(5000) | Out-Null
    [void]$p3.WaitForExit(6000)
    $p4 = Launch @('--autostart')
    Start-Sleep -Seconds 4
    $vis4 = [U]::Islands([uint32]$p4.Id, $true)
    $s4 = $vis4 | Where-Object { (DisplayOf $_) -eq $secondDisplay } | Select-Object -First 1
    $r4 = Rect $s4
    Check 'Saved position restored after restart' ([Math]::Abs($r4.L - $dragged.L) -le 1 -and [Math]::Abs($r4.T - $dragged.T) -le 1) "after restart $(RectStr $r4), before $(RectStr $dragged)"

    [U]::Step = 'right-click home'
    $state = ([U]::Title($s4) -split '\|' | Where-Object { $_ -match '^phase=|^paused' }) -join '|'
    $oth4 = @{}; foreach ($h in $vis4 | Where-Object { $_ -ne $s4 }) { $oth4[[string]$h] = Rect $h }
    RightClickAt (($r4.L + $r4.R) / 2) (($r4.T + $r4.B) / 2); Start-Sleep -Milliseconds 700
    $rh = Rect $s4; $hr = $homeRects[[string]$second]
    Check 'Right-click returns the island home (same spot as at first launch)' ([Math]::Abs($rh.L - $hr.L) -le 1 -and [Math]::Abs($rh.T - $hr.T) -le 1 -and ($rh.R - $rh.L) -eq ($hr.R - $hr.L)) "now $(RectStr $rh), home $(RectStr $hr)"
    Check 'Right-click does not open anything' ((Mode $s4) -eq 'Pill')
    $state2 = ([U]::Title($s4) -split '\|' | Where-Object { $_ -match '^phase=|^paused' }) -join '|'
    Check 'Right-click does not pause, reset or end the session' ($state -eq $state2 -and $state -match 'phase=Work') "$state -> $state2"
    Check 'Right-click does not move islands on other displays' (@($oth4.Keys | Where-Object { $o = Rect ([IntPtr][long]$_); $q = $oth4[$_]; $o.L -ne $q.L -or $o.T -ne $q.T }).Count -eq 0)
    Shot $s4 '13-home' 30
    (Launch @('--exit')).WaitForExit(5000) | Out-Null
    Check 'Graceful exit (20-min instance)' ($p4.WaitForExit(6000))

    [U]::Step = 'edge peek'
    $sf = Join-Path $data 'settings.json'
    $raw = [IO.File]::ReadAllText($sf)
    $raw = [regex]::Replace($raw, '"EdgePeek"\s*:\s*false', '"EdgePeek":true')
    [IO.File]::WriteAllText($sf, $raw)
    Check 'Test profile switched edge peek on' ($raw -match '"EdgePeek":true')
    [void][U]::SetCursorPos($cursor.X, $cursor.Y)
    $p5 = Launch @('--autostart')
    Start-Sleep -Seconds 5
    $vis5 = [U]::Islands([uint32]$p5.Id, $true)
    $pk = $vis5 | Where-Object { (DisplayOf $_) -eq $secondDisplay } | Select-Object -First 1
    $rp = Rect $pk; $scr = $screens | Where-Object { $_.DeviceName -eq $secondDisplay }
    Check 'Edge peek (optional): tucks into a thin sliver at the top edge' ([U]::Title($pk) -match '\|peek' -and ($rp.B - $rp.T) -le 5 -and $rp.T -eq $scr.Bounds.Top) "window $(RectStr $rp)"
    [void][U]::SetCursorPos([int](($rp.L + $rp.R) / 2), [int]($rp.T + 1)); Start-Sleep -Milliseconds 700
    $ro = Rect $pk
    Check 'Edge peek: pointing at the sliver brings the island back' (($ro.B - $ro.T) -ge 22 -and [U]::Title($pk) -notmatch '\|peek') "window $(RectStr $ro)"
    (Launch @('--exit')).WaitForExit(5000) | Out-Null
    Check 'Graceful exit (peek instance)' ($p5.WaitForExit(6000))
}
finally {
    [void][U]::SetCursorPos($cursor.X, $cursor.Y)
    [U]::Step = 'exit'
    [Probe]::Stop()
    foreach ($q in @($p, $p3, $p4, $p5)) { if ($q -and -not $q.HasExited) { (Launch @('--exit')).WaitForExit(5000) | Out-Null; if (-not $q.WaitForExit(5000)) { $q.Kill() } } }
    [U]::Run = $false; Start-Sleep -Milliseconds 120
}

$hits = @([U]::Hits.ToArray())
Check 'Forest Focus NEVER held keyboard focus during the whole run' ($hits.Count -eq 0) ("{0} foreground samples at 50 ms; {1}" -f [U]::Samples, (($hits | Select-Object -First 3) -join ' / '))
$log = Join-Path $data 'error.log'
Check 'No errors logged by the app' (-not (Test-Path $log)) $(if (Test-Path $log) { (Get-Content $log -TotalCount 2) -join ' ' } else { '' })
$results | Format-Table -AutoSize -Wrap | Out-String -Width 250
"Screenshots: $OutDir"
if ($results | Where-Object Result -eq 'FAIL') { exit 1 }
