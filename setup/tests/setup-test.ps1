# The end-to-end test of "Forest Focus Setup.exe" and "Forest Focus Uninstall.exe".
#
# Every run happens without a window inside a new test root (the /testroot switch): the real Start menu, the
# real registry keys, the real program and data folders and a running Forest Focus are never touched. The script
# proves that itself: it writes down the real places before it starts, compares them after the first install
# (and stops if anything differs) and again at the very end. Besides the two files it starts only Windows' own
# compiler and its small stand-in (tests\StandIn.cs); the uninstaller's copy in the test root's Temp folder has
# itself deleted by a hidden cmd.exe, as it does on a real PC.
#
#   -Dir PATH        the folder with the two files (default: ..\..\share)
#   -PlainDir PATH   optional: a folder with a Setup that was built without TopLeaf, to check that the option
#                    does not exist there (only needed when the Setup in -Dir carries a TopLeaf setup)
#   -Root PATH       where the test roots are made (default: ..\..\obj\setup\testroot); a new folder per run
#   -Keep            leave the test root on disk afterwards (it always stays when a check failed)
#   -Strict          a file of the real data folder that got a new size or time, or a new file there, is a FAIL
#                    even while a Forest Focus is running (which saves its settings there every few minutes)
#
# Works with a test build (build-setup.ps1 -TestOnly) and with a release build: every run gets /testroot.
param([string]$Dir, [string]$PlainDir, [string]$Root, [switch]$Keep, [switch]$Strict)
$ErrorActionPreference = 'Stop'
try { (Get-Process -Id $PID).PriorityClass = 'BelowNormal' } catch { }   # the programs it starts inherit this: a test never takes frames from a game in front
$here = $PSScriptRoot
$repo = Split-Path (Split-Path $here -Parent) -Parent
if (-not $Dir)  { $Dir  = Join-Path $repo 'share' }
if (-not $Root) { $Root = Join-Path $repo 'obj\setup\testroot' }
if (-not (Test-Path -LiteralPath $Dir -PathType Container)) { throw "The folder with the two files does not exist: $Dir (build them first: setup\build-setup.ps1 -TestOnly)" }
$Dir = (Resolve-Path -LiteralPath $Dir).Path
$setupExe = Join-Path $Dir 'Forest Focus Setup.exe'
$uninstallExe = Join-Path $Dir 'Forest Focus Uninstall.exe'
foreach ($f in $setupExe, $uninstallExe) { if (-not (Test-Path -LiteralPath $f -PathType Leaf)) { throw "Missing: $f (build it first: setup\build-setup.ps1 -TestOnly)" } }

# A test build says so in its description, and only a test build refuses to work without /testroot.
function Test-TestBuild([string]$exe) { return [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileDescription -like '*(test build)' }
$testBuild = Test-TestBuild $setupExe
if ((Test-TestBuild $uninstallExe) -ne $testBuild) { throw 'The two files are not the same kind of build (one is a test build, the other is not). Build both again.' }

$clock = [Diagnostics.Stopwatch]::StartNew()
$stamp = Get-Date -Format 'HHmmss'
New-Item -ItemType Directory -Force $Root | Out-Null
$run = Join-Path (Resolve-Path -LiteralPath $Root).Path "t$stamp"
if (Test-Path -LiteralPath $run) { throw "The test root exists already: $run" }
if ($run.Length -gt 160) { throw "The test root's path is too long for an install folder inside it ($($run.Length) characters, 160 at most): give a shorter one with -Root" }
New-Item -ItemType Directory -Force $run, "$run\tools", "$run\tmp" | Out-Null
$realTemp = [IO.Path]::GetTempPath().TrimEnd('\')
$env:TEMP = $env:TMP = "$run\tmp"   # scratch files of the compiler and of everything started here stay in the test root

$script:pass = 0; $script:fail = 0; $script:skip = 0; $script:notes = 0
$script:boxes = @(); $script:standIns = @()
function Check([bool]$ok, [string]$what) {
    if ($ok) { $script:pass++; Write-Host "  PASS  $what" } else { $script:fail++; Write-Host "  FAIL  $what" }
}
function Skip([string]$what) { $script:skip++; Write-Host "  SKIP  $what" }
function Note([string]$what) { $script:notes++; Write-Host "  NOTE  $what" }
function Section([string]$name, [scriptblock]$body) {
    Write-Host ''
    Write-Host $name
    try { & $body } catch { $script:fail++; Write-Host "  FAIL  this part stopped with an error: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))" }
}

# ---------------------------------------------------------------------------------------------- helpers
$sha256 = [Security.Cryptography.SHA256]::Create()
function Get-Hex([byte[]]$bytes) { return [BitConverter]::ToString($bytes).Replace('-', '') }
function Get-Sha([string]$file) {
    $s = [IO.File]::Open($file, 'Open', 'Read', 'ReadWrite,Delete')
    try { return Get-Hex $sha256.ComputeHash($s) } finally { $s.Dispose() }
}
function Join-Names([string[]]$names) {
    $list = @($names)
    [Array]::Sort($list, [StringComparer]::OrdinalIgnoreCase)   # the same order on every PC, whatever its language
    return ($list -join '|')
}
function Get-Names([string]$dir) {
    if (-not (Test-Path -LiteralPath $dir)) { return '(not there)' }
    return (Join-Names @(Get-ChildItem -LiteralPath $dir -Force | ForEach-Object Name))
}
function Get-Text([string]$file) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { return '' }
    return [IO.File]::ReadAllText($file)
}
function Get-Lines([string]$file) { return , @((Get-Text $file) -split "`r?`n" | Where-Object { $_ -ne '' }) }
function Wait-Until([scriptblock]$condition, [int]$seconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $seconds) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 200 }
    return [bool](& $condition)
}

# The name the programs make from a test root's folder (SETUP brief, section 6): worked out here a second time,
# so the test also checks that rule.
function Get-TestName([string]$folder) {
    $full = [IO.Path]::GetFullPath($folder).TrimEnd('\').ToLowerInvariant()
    return (Get-Hex $sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($full))).Substring(0, 16)
}

# Each part of the test gets a sandbox of its own: a folder in the test root, which the programs take as their
# /testroot. Its registry branch is HKCU\Software\ForestFocusSetupTest\<name made from the folder>.
function New-Sandbox([string]$name) {
    $r = Join-Path $run $name
    New-Item -ItemType Directory -Force $r | Out-Null
    $box = [pscustomobject]@{
        Root = $r; Id = (Get-TestName $r); Log = "$r\log.txt"
        Local = "$r\LocalAppData"; StartMenu = "$r\StartMenu"; Temp = "$r\Temp"
        Dir = "$r\LocalAppData\Programs\ForestFocus"; Data = "$r\LocalAppData\ForestFocus"
        Link = "$r\StartMenu\Forest Focus.lnk"
        Fragment = "$r\LocalAppData\Microsoft\Windows Terminal\Fragments\ForestFocus\forest-focus.json"
        Calls = "$r\topleaf-calls.txt"; Launches = "$r\launch-calls.txt"
        Instance = ".t$stamp-$name"
    }
    $script:boxes += $box
    return $box
}
$testBranch = 'Software\ForestFocusSetupTest'
function Open-TestKey($box, [string]$sub) { return [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$testBranch\$($box.Id)\$sub", $false) }
function Test-Key($box, [string]$sub) { $k = Open-TestKey $box $sub; if ($k) { $k.Dispose(); return $true }; return $false }
function Get-Reg($box, [string]$sub, [string]$name) {
    $k = Open-TestKey $box $sub
    if (-not $k) { return $null }
    try { return , $k.GetValue($name, $null, 'DoNotExpandEnvironmentNames') } finally { $k.Dispose() }
}
function Get-RegKind($box, [string]$sub, [string]$name) {
    $k = Open-TestKey $box $sub
    if (-not $k) { return '' }
    try { if ($k.GetValueNames() -contains $name) { return [string]$k.GetValueKind($name) }; return '' } finally { $k.Dispose() }
}
function Get-RegDump($box, [string]$sub) {
    $k = Open-TestKey $box $sub
    if (-not $k) { return '(no key)' }
    try {
        return (@($k.GetValueNames() | Sort-Object | ForEach-Object {
            $v = $k.GetValue($_, $null, 'DoNotExpandEnvironmentNames'); if ($v -is [array]) { $v = $v -join ';' }
            "$_=$v [$($k.GetValueKind($_))]" }) -join "`n")
    } finally { $k.Dispose() }
}
function Set-Reg($box, [string]$sub, [string]$name, $value, [string]$kind) {   # only ever inside the test branch
    $k = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("$testBranch\$($box.Id)\$sub")
    try { $k.SetValue($name, $value, [Microsoft.Win32.RegistryValueKind]$kind) } finally { $k.Dispose() }
}
function Remove-RegValue($box, [string]$sub, [string]$name) {
    $k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$testBranch\$($box.Id)\$sub", $true)
    if ($k) { try { $k.DeleteValue($name, $false) } finally { $k.Dispose() } }
}
function Remove-RegKey($box, [string]$sub) {
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree("$testBranch\$($box.Id)\$sub", $false)
}
$disabled = [byte[]](3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)   # what Task Manager stores for "disabled"
$enabled = [byte[]](2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)

# Starts one of the programs without a window, with its output caught. Only this function starts them, and it
# refuses a start that is not inside this test's root and windowless. The one exception is the check of a test
# build's lock (-LockProbe), which it only allows for a file that is a test build.
function Start-Exe([string]$exe, [string[]]$arguments, [switch]$LockProbe) {
    if ($LockProbe) {
        if (-not (Test-TestBuild $exe)) { throw "This is not a test build, so it is never started without /testroot: $exe" }
    } else {
        $inRoot = @($arguments | Where-Object { $_ -like '/testroot=*' -and $_.Substring(10).StartsWith("$run\", [StringComparison]::OrdinalIgnoreCase) }).Count -eq 1
        $noWindow = @($arguments | Where-Object { $_ -eq '/silent' -or $_ -like '/snapshot=*' }).Count -gt 0
        if (-not $inRoot -or -not $noWindow) { throw "This test starts the programs only inside its test root and without a window: $(Split-Path $exe -Leaf) $($arguments -join ' ')" }
    }
    $psi = New-Object Diagnostics.ProcessStartInfo $exe
    $psi.Arguments = (@($arguments | ForEach-Object { if ($_ -match '[\s"|]') { '"' + $_ + '"' } else { $_ } }) -join ' ')
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true; $psi.RedirectStandardOutput = $true; $psi.WorkingDirectory = $run
    $p = [Diagnostics.Process]::Start($psi)
    return [pscustomobject]@{ Process = $p; Read = $p.StandardOutput.ReadToEndAsync(); Watch = [Diagnostics.Stopwatch]::StartNew() }
}
# Code: the exit code. Out: what it printed. Seconds: how long it ran. Tail: how long after its end the output
# was still open (the uninstaller's copy, which goes on when the program in the install folder has ended).
function Wait-Exe($started, [int]$seconds = 120) {
    $p = $started.Process
    if ($p.WaitForExit($seconds * 1000)) { $code = $p.ExitCode; $took = ($p.ExitTime - $p.StartTime).TotalSeconds }
    else { $code = -999; $took = $started.Watch.Elapsed.TotalSeconds; try { $p.Kill() } catch { } }   # the process this script started itself
    $tail = [Diagnostics.Stopwatch]::StartNew()
    $out = ''
    if ($started.Read.Wait(60000)) { $out = $started.Read.Result.Trim() }
    $p.Dispose()
    return [pscustomobject]@{ Code = $code; Out = $out; Seconds = $took; Tail = $tail.Elapsed.TotalSeconds }
}
function Invoke-Exe([string]$exe, [string[]]$arguments) { return Wait-Exe (Start-Exe $exe $arguments) }
function Get-SandboxArguments($box, [string[]]$more) { return @("/testroot=$($box.Root)", '/silent', "/log=$($box.Log)") + @($more) }
function Setup($box, [string[]]$more, [string]$exe = $setupExe) { return Invoke-Exe $exe (Get-SandboxArguments $box $more) }
function Uninstall($box, [string[]]$more, [string]$exe = $uninstallExe) { return Invoke-Exe $exe (Get-SandboxArguments $box $more) }

# Which processes named ForestFocus run, and from which file: read with the "limited information" right only.
Add-Type -Namespace ForestFocusSetupTest -Name Native -MemberDefinition @'
[DllImport("kernel32.dll", SetLastError = true)]
public static extern IntPtr OpenProcess(int access, bool inherit, int id);
[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool QueryFullProcessImageName(IntPtr process, int flags, System.Text.StringBuilder path, ref int size);
[DllImport("kernel32.dll")]
public static extern bool CloseHandle(IntPtr handle);
'@
function Get-AppProcesses {
    foreach ($p in [Diagnostics.Process]::GetProcessesByName('ForestFocus')) {
        $path = '?'
        $h = [ForestFocusSetupTest.Native]::OpenProcess(0x1000, $false, $p.Id)
        if ($h -ne [IntPtr]::Zero) {
            $sb = New-Object Text.StringBuilder 1024; $n = $sb.Capacity
            if ([ForestFocusSetupTest.Native]::QueryFullProcessImageName($h, 0, $sb, [ref]$n)) { $path = $sb.ToString(0, $n) }
            [void][ForestFocusSetupTest.Native]::CloseHandle($h)
        }
        [pscustomobject]@{ Id = $p.Id; Path = $path }
        $p.Dispose()
    }
}
function Get-TestCopyCount { return @(Get-AppProcesses | Where-Object { $_.Path.StartsWith("$run\", [StringComparison]::OrdinalIgnoreCase) }).Count }

# ---------------------------------------------------------------------------------------------- the real places
$placeData = 'the real %LOCALAPPDATA%\ForestFocus (names, sizes, times)'
$placeLive = 'the running Forest Focus (process id and file)'
function Get-Listing([string]$dir, [switch]$Deep) {
    if (-not (Test-Path -LiteralPath $dir)) { return @('(not there)') }
    return @(Get-ChildItem -LiteralPath $dir -Force -Recurse:$Deep | Sort-Object FullName | ForEach-Object {
        $_.Refresh()   # ask the entry itself: Windows brings the times in a folder's own list of its sub-folders up to date only later
        $size = if ($_.PSIsContainer) { 'folder' } else { $_.Length }
        "$($_.FullName.Substring($dir.Length + 1))|$size|$($_.LastWriteTimeUtc.Ticks)" })
}
function Get-RealPlaces {
    $state = [ordered]@{}
    $windows = 'Software\Microsoft\Windows\CurrentVersion'
    foreach ($sub in 'Run', 'Explorer\StartupApproved\Run') {
        $lines = @()
        $k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$windows\$sub", $false)
        if ($k) {
            try { foreach ($n in ($k.GetValueNames() | Sort-Object)) { $v = $k.GetValue($n, $null, 'DoNotExpandEnvironmentNames'); if ($v -is [byte[]]) { $v = Get-Hex $v }; $lines += "$n|$v" } } finally { $k.Dispose() }
        }
        $state["the real registry key ...\$sub (its values)"] = $lines
    }
    $names = @()
    $k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$windows\Uninstall", $false)
    if ($k) { try { $names = @($k.GetSubKeyNames() | Sort-Object) } finally { $k.Dispose() } }
    $state['the real registry key ...\Uninstall (the names under it)'] = $names
    $local = [Environment]::GetFolderPath('LocalApplicationData')
    # A Forest Focus (and a TopLeaf) that is really installed on this PC: every value of its Installed apps entry,
    # and every file of its folder. The names under ...\Uninstall and the top level of ...\Programs alone would
    # not show a changed value or a replaced file.
    $installed = @(Join-Path $local 'Programs\ForestFocus')
    foreach ($app in 'ForestFocus', 'TopLeaf') {
        $lines = @('(no entry)')
        $k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$windows\Uninstall\$app", $false)
        if ($k) {
            try {
                $lines = @(foreach ($n in ($k.GetValueNames() | Sort-Object)) {
                    $v = $k.GetValue($n, $null, 'DoNotExpandEnvironmentNames')
                    if ($v -is [byte[]]) { $v = Get-Hex $v } elseif ($v -is [array]) { $v = $v -join ';' }
                    "$n|$v|$($k.GetValueKind($n))" })
                $where = ([string]$k.GetValue('InstallLocation', '')).TrimEnd('\')
                if ($app -eq 'ForestFocus' -and $where -match '^[A-Za-z]:\\' -and $installed -notcontains $where) { $installed += $where }
            } finally { $k.Dispose() }
        }
        $state["the real Installed apps entry of $app (every value)"] = $lines
    }
    $state['the real %LOCALAPPDATA%\Programs (names, sizes, times)'] = Get-Listing (Join-Path $local 'Programs')
    $count = 0
    foreach ($dir in $installed) {
        $count++
        $state["the real install folder of Forest Focus$(if ($count -gt 1) { " ($count)" }) (every file in it: names, sizes, times)"] = Get-Listing $dir -Deep
    }
    $state[$placeData] = Get-Listing (Join-Path $local 'ForestFocus')
    $state['the real Start menu Programs folder (names, sizes, times)'] = Get-Listing ([Environment]::GetFolderPath('Programs'))
    $state['the real Windows Terminal Fragments folder (everything in it)'] = Get-Listing (Join-Path $local 'Microsoft\Windows Terminal\Fragments') -Deep
    $state['the real temporary folder (files and folders that Setup or Uninstall would make)'] = @(Get-ChildItem -LiteralPath $realTemp -Force -Filter 'ForestFocus-*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'ForestFocus-setup-*' -or $_.Name -like 'ForestFocus-uninstall-*' } | ForEach-Object Name | Sort-Object)
    # The live copy: a process named ForestFocus whose file is not in this test root, and not in an engineer's
    # work folder or a build's obj folder (from those, short-lived copies are run off-screen for pictures).
    $state[$placeLive] = @(Get-AppProcesses | Where-Object { -not $_.Path.StartsWith("$run\", [StringComparison]::OrdinalIgnoreCase) -and $_.Path -notmatch '\\(work|obj)\\' } | ForEach-Object { "$($_.Id)|$($_.Path)" } | Sort-Object)
    return $state
}
# Compares with what was written down at the start. What differs is named by its entry, never by its content.
function Compare-RealPlaces($before, [string]$when) {
    $now = Get-RealPlaces
    $same = $true
    $stillLive = @(@($before[$placeLive]) | Where-Object { @($now[$placeLive]) -ccontains $_ })
    foreach ($place in $before.Keys) {
        $was = @($before[$place]); $is = @($now[$place])
        if ($place -eq $placeLive) {
            $gone = @($was | Where-Object { $is -cnotcontains $_ })
            $ok = $gone.Count -eq 0
            if (-not $ok) {
                $detail = "NO LONGER RUNNING: process $(@($gone | ForEach-Object { $_.Split('|')[0] }) -join ', ')"
                # Setup and Uninstall start nothing outside a test root, so a new process from the same file was started by somebody else
                $again = @($is | Where-Object { $was -cnotcontains $_ -and @($gone | ForEach-Object { $_.Split('|')[1] }) -contains $_.Split('|')[1] })
                if ($again.Count -gt 0) { $detail += "; the same file runs again as process $(@($again | ForEach-Object { $_.Split('|')[0] }) -join ', '), so it was closed and started again meanwhile" }
            }
            elseif ($was.Count -eq 0) { $detail = 'none was running at the start' }
            else { $detail = "process $(@($was | ForEach-Object { $_.Split('|')[0] }) -join ', ') still runs" }
            if (-not $ok) { $same = $false }
            Check $ok "untouched ${when}: $place ($detail)"
            continue
        }
        $wasNames = @($was | ForEach-Object { $_.Split('|')[0] }); $isNames = @($is | ForEach-Object { $_.Split('|')[0] })
        $missing = @($wasNames | Where-Object { $isNames -cnotcontains $_ })
        $new = @($isNames | Where-Object { $wasNames -cnotcontains $_ })
        $changed = @($was | Where-Object { $is -cnotcontains $_ } | ForEach-Object { $_.Split('|')[0] } | Where-Object { $missing -cnotcontains $_ })
        $differences = @()
        if ($missing.Count -gt 0) { $differences += "MISSING: $($missing -join ', ')" }
        if ($new.Count -gt 0) { $differences += "NEW: $($new -join ', ')" }
        if ($changed.Count -gt 0) { $differences += "CHANGED: $($changed -join ', ')" }
        # The running Forest Focus saves its settings into its data folder every few minutes, and makes new files
        # there while it is used. Setup and Uninstall have no code that writes into the data folder: all they can
        # do to it is delete it. So with a live copy running, only a missing entry is their trace.
        if ($place -eq $placeData -and -not $Strict -and $stillLive.Count -gt 0 -and $missing.Count -eq 0 -and $differences.Count -gt 0) {
            Check $true "untouched ${when}: $place ($($was.Count) entries, none is missing)"
            Note "the Forest Focus that is running (process $($stillLive[0].Split('|')[0])) wrote into its data folder meanwhile: $($differences -join '; '). With -Strict this counts as a FAIL."
            continue
        }
        $ok = $differences.Count -eq 0
        if (-not $ok) { $same = $false }
        Check $ok "untouched ${when}: $place ($(if ($ok) { "$($was.Count) entries" } else { $differences -join '; ' }))"
    }
    return $same
}

function Remove-Tree([string]$dir) {
    # Removes a folder of this test. A link inside it is removed as a link and never followed.
    if (-not ($dir -eq $run -or $dir.StartsWith("$run\", [StringComparison]::OrdinalIgnoreCase))) { throw "Not inside the test root: $dir" }
    foreach ($e in @(Get-ChildItem -LiteralPath $dir -Force)) {
        if ($e.Attributes -band [IO.FileAttributes]::ReparsePoint) { if ($e.PSIsContainer) { [IO.Directory]::Delete($e.FullName, $false) } else { [IO.File]::Delete($e.FullName) } }
        elseif ($e.PSIsContainer) { Remove-Tree $e.FullName }
        else { $e.Attributes = 'Normal'; [IO.File]::Delete($e.FullName) }
    }
    [IO.Directory]::Delete($dir, $false)
}

# ---------------------------------------------------------------------------------------------- what is tested
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($setupExe).FileVersion
Write-Host 'Forest Focus Setup and Uninstall: end-to-end test'
Write-Host "  files:      $Dir"
if ($testBuild) { Write-Host '  kind:       TEST BUILD (refuses to work without /testroot)' }
else { Write-Host '  kind:       RELEASE BUILD (this script still gives /testroot to every run)' }
Write-Host "  version:    $version"
Write-Host "  test root:  $run"

# What a Setup carries inside. It is only read here, never run.
function Read-Carried([string]$exe) {
    $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
    $table = @{}
    foreach ($n in $asm.GetManifestResourceNames()) {
        $s = $asm.GetManifestResourceStream($n)
        try { $table[$n] = [pscustomobject]@{ Sha = (Get-Hex $sha256.ComputeHash($s)); Length = $s.Length } } finally { $s.Dispose() }
    }
    return $table
}
$files = @('ForestFocus.exe', 'ForestFocus.exe.config', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll', 'Uninstall Forest Focus.exe', 'THIRD-PARTY-NOTICES.txt')
$carried = Read-Carried $setupExe
$payload = @{}; $payloadBytes = 0
foreach ($f in $files) {
    $entry = $carried['payload.' + $f.Replace(' ', '_')]
    if (-not $entry) { throw "The Setup under test does not carry $f" }
    $payload[$f] = $entry.Sha; $payloadBytes += $entry.Length
}
$carriesTopLeaf = $carried.ContainsKey('carried.TopLeaf-Setup.exe')
Write-Host "  TopLeaf:    $(if ($carriesTopLeaf) { 'this Setup carries a TopLeaf setup (in a test root it is written to the Temp folder, never run)' } else { 'this Setup carries no TopLeaf setup' })"

# Is this folder exactly an install: every file equal to the payload, nothing temporary left, nothing else?
function Test-Install([string]$dir, [string[]]$alsoThere = @()) {
    if (-not (Test-Path -LiteralPath $dir)) { return $false }
    foreach ($f in $files) {
        $path = Join-Path $dir $f
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
        if ((Get-Sha $path) -ne $payload[$f]) { return $false }
    }
    return (Get-Names $dir) -eq (Join-Names ($files + $alsoThere))
}
function Get-Shortcut([string]$link) {
    # Read through the shell's own object, which gives every letter of a path (also the non-English ones). Nothing is changed.
    if (-not (Test-Path -LiteralPath $link -PathType Leaf)) { return $null }
    $item = (New-Object -ComObject Shell.Application).NameSpace((Split-Path $link -Parent)).ParseName((Split-Path $link -Leaf))
    if (-not $item -or -not $item.IsLink) { return $null }
    $inside = $item.GetLink
    return [pscustomobject]@{ TargetPath = $inside.Path; WorkingDirectory = $inside.WorkingDirectory; Description = $inside.Description }
}
function New-Marker([string]$file) { New-Item -ItemType File -Force $file | Out-Null }
function Add-WindowsTerminal($box) { New-Marker "$($box.Local)\Microsoft\WindowsApps\wt.exe" }   # the (empty) marker that says "Windows Terminal is there"

# The stand-in for "the running Forest Focus": it holds the app's one-copy mark with a suffix and ends when the
# exit signal with that suffix is set (or ignores it: -Deaf). It has no window and ends by itself after a minute.
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$standIn = "$run\tools\StandIn.exe"
& $csc /nologo /target:winexe /optimize+ /warn:4 /codepage:65001 "/out:$standIn" /r:System.dll (Join-Path $here 'StandIn.cs') | Out-Host
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $standIn)) { throw 'The stand-in could not be compiled' }
function Start-StandIn([string]$exe, [string]$instance, [switch]$Deaf) {
    $ready = "$run\tools\ready-$([Guid]::NewGuid().ToString('N').Substring(0, 8)).txt"
    $psi = New-Object Diagnostics.ProcessStartInfo $exe
    $psi.Arguments = "--instance=$instance $(if ($Deaf) { '--deaf ' })`"--ready=$ready`""
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true; $psi.WorkingDirectory = $run
    $p = [Diagnostics.Process]::Start($psi)
    $script:standIns += $p
    if (-not (Wait-Until { Test-Path -LiteralPath $ready } 10)) { throw "The stand-in did not start: $exe" }
    return $p
}
function Stop-StandIn($p) { if (-not $p.HasExited) { $p.Kill(); [void]$p.WaitForExit(5000) } }   # a process this script started, by its own handle
function Copy-StandIn([string]$dir) {
    New-Item -ItemType Directory -Force $dir | Out-Null
    Copy-Item -LiteralPath $standIn -Destination (Join-Path $dir 'ForestFocus.exe') -Force
    return (Join-Path $dir 'ForestFocus.exe')
}

$before = Get-RealPlaces
$live = @($before[$placeLive])
Write-Host "  live copy:  $(if ($live.Count -eq 0) { 'no Forest Focus is running outside the test' } else { "a Forest Focus is running outside the test (process $(@($live | ForEach-Object { $_.Split('|')[0] }) -join ', ')); it must still be there at the end" })"

$done = 'Forest Focus is installed'
$upToDate = 'Forest Focus is up to date'
$startMenuHint = 'Open it any time from the Start menu.'
$sproutHint = 'Look at the top of your screen: the small sprout is Forest Focus. Click it to open.'
$u = 'Uninstall\ForestFocus'
$approved = 'Explorer\StartupApproved\Run'

try {
    # ========================================================================================== fresh install
    Section 'Fresh install (/silent /nolaunch)' {
        $b = New-Sandbox 'a'
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 0) "exit code 0 (got $($r.Code))"
        Check ($r.Out -eq "$done | $startMenuHint") "one line says what happened: $($r.Out)"
        Check (Test-Install $b.Dir) 'every file is there and equal (SHA-256) to the payload, and nothing else is in the folder'
        Check ((Get-Sha "$($b.Dir)\Uninstall Forest Focus.exe") -eq (Get-Sha $uninstallExe)) 'the uninstaller in the folder is the same program as "Forest Focus Uninstall.exe"'
        $marked = @($files | Where-Object { Get-Item -LiteralPath "$($b.Dir)\$_" -Stream 'Zone.Identifier' -ErrorAction SilentlyContinue })
        Check ($marked.Count -eq 0) 'no installed file carries the "came from the internet" mark (a Zone.Identifier stream), so Windows does not warn at every start'
        $link = Get-Shortcut $b.Link
        Check ($link -and $link.TargetPath -eq "$($b.Dir)\ForestFocus.exe") 'the Start menu shortcut points at the exe'
        Check ($link -and $link.WorkingDirectory -eq $b.Dir -and $link.Description -eq 'Forest Focus') 'the shortcut starts in the install folder and is called Forest Focus'
        Check ((Get-Names $b.StartMenu) -eq 'Forest Focus.lnk') 'nothing else is in the Start menu folder (no desktop shortcut either: the test root has no other place)'
        Check ((Get-Reg $b $u 'DisplayName') -eq 'Forest Focus') 'registry: DisplayName'
        $appVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo("$($b.Dir)\ForestFocus.exe").FileVersion
        Check ((Get-Reg $b $u 'DisplayVersion') -eq $appVersion -and $appVersion -eq $version) "registry: DisplayVersion is the file version of the installed exe ($appVersion); Setup has the same"
        Check ((Get-Reg $b $u 'Publisher') -eq 'Forest Focus') 'registry: Publisher'
        Check ((Get-Reg $b $u 'DisplayIcon') -eq "$($b.Dir)\ForestFocus.exe,0") 'registry: DisplayIcon'
        Check ((Get-Reg $b $u 'InstallLocation') -eq $b.Dir) 'registry: InstallLocation'
        Check ((Get-Reg $b $u 'InstallDate') -eq (Get-Date -Format 'yyyyMMdd')) 'registry: InstallDate'
        Check ((Get-Reg $b $u 'UninstallString') -eq "`"$($b.Dir)\Uninstall Forest Focus.exe`"") 'registry: UninstallString (in quotes)'
        Check ((Get-Reg $b $u 'QuietUninstallString') -eq "`"$($b.Dir)\Uninstall Forest Focus.exe`" /silent") 'registry: QuietUninstallString (the same with /silent)'
        Check ((Get-Reg $b $u 'NoModify') -eq 1 -and (Get-Reg $b $u 'NoRepair') -eq 1 -and (Get-RegKind $b $u 'NoModify') -eq 'DWord') 'registry: NoModify 1, NoRepair 1'
        $kb = [int][Math]::Ceiling($payloadBytes / 1024)
        Check ((Get-Reg $b $u 'EstimatedSize') -eq $kb -and (Get-RegKind $b $u 'EstimatedSize') -eq 'DWord') "registry: EstimatedSize in KB ($kb)"
        $list = Get-Reg $b $u 'Files'
        Check (($list -join '|') -eq ($files -join '|') -and (Get-RegKind $b $u 'Files') -eq 'MultiString') 'registry: Files is the list of installed file names'
        Check ((Get-Reg $b $u 'TerminalLook') -eq 0 -and (Get-Reg $b $u 'TopLeafBySetup') -eq 0) 'registry: TerminalLook 0, TopLeafBySetup 0'
        Check ((Get-Reg $b 'Run' 'ForestFocus') -eq "`"$($b.Dir)\ForestFocus.exe`" --startup") 'start with Windows is on: the Run value is "<folder>\ForestFocus.exe" --startup'
        Check (-not (Test-Path $b.Launches)) '/nolaunch: the app was not started'
        Check (-not (Test-Path $b.Fragment) -and -not (Test-Path $b.Calls)) 'no Terminal file and no TopLeaf unless asked'
        Check ((Get-Names $b.Root) -eq 'LocalAppData|log.txt|StartMenu') "nothing else was made in the test root ($(Get-Names $b.Root))"
        $log = Get-Text $b.Log
        Check ($log -match 'Copying files' -and $log -match 'Adding it to the Start menu' -and $log -match 'Turning on start with Windows' -and $log -notmatch 'Exception') 'the log has a line per step and no error'
    }
    Write-Host ''
    Write-Host 'The real places after the first install (the test stops here if one of them differs)'
    $safe = Compare-RealPlaces $before 'by the first install'
    if (-not $safe) {
        $script:fail++
        Write-Host '  FAIL  STOPPED: a real place changed. Nothing more is run.'
    } else {

    Section 'Starting the app after the install' {
        $b = New-Sandbox 'b'
        $r = Setup $b @()
        Check ($r.Code -eq 0 -and $r.Out -eq "$done | $sproutHint") "without /nolaunch the last line says where to look: $($r.Out)"
        Check ((Get-Text $b.Launches).Trim() -eq "`"$($b.Dir)\ForestFocus.exe`"") 'in a test root the start of the installed exe is only written down (launch-calls.txt)'
        Check ((Get-TestCopyCount) -eq 0) 'no Forest Focus was started from the test root'
    }

    Section 'Start with Windows: /noautostart, and a fresh "on" after Task Manager had it disabled' {
        $b = New-Sandbox 'c'
        Set-Reg $b 'Run' 'ForestFocus' '"C:\Somewhere Old\ForestFocus.exe" --startup' 'String'
        Set-Reg $b 'Run' 'SomethingElse' 'C:\other.exe' 'String'
        $r = Setup $b '/nolaunch', '/noautostart'
        Check ($r.Code -eq 0 -and (Test-Install $b.Dir)) 'installed'
        Check ($null -eq (Get-Reg $b 'Run' 'ForestFocus')) '/noautostart: there is no Run value named ForestFocus (an old one was deleted)'
        Check ((Get-Reg $b 'Run' 'SomethingElse') -eq 'C:\other.exe') 'the Run value of another program is still there'
        $b = New-Sandbox 'c2'
        Set-Reg $b $approved 'ForestFocus' $disabled 'Binary'
        Set-Reg $b $approved 'SomethingElse' $disabled 'Binary'
        $r = Setup $b '/nolaunch'
        Check ((Get-Reg $b 'Run' 'ForestFocus') -eq "`"$($b.Dir)\ForestFocus.exe`" --startup") 'on: the Run value is written'
        Check ($null -eq (Get-Reg $b $approved 'ForestFocus')) 'on: the "disabled" mark under StartupApproved\Run is deleted'
        Check ($null -ne (Get-Reg $b $approved 'SomethingElse')) 'the mark of another program is still there'
    }

    Section 'Forest colours in Windows Terminal (/terminal)' {
        $b = New-Sandbox 'd'
        Add-WindowsTerminal $b
        $r = Setup $b '/nolaunch', '/terminal'
        Check ($r.Code -eq 0 -and $r.Out -eq "$done | $startMenuHint") "installed: $($r.Out)"
        Check (Test-Path $b.Fragment) 'the fragment file is at ...\Microsoft\Windows Terminal\Fragments\ForestFocus\forest-focus.json'
        $bytes = [IO.File]::ReadAllBytes($b.Fragment)
        Check ($bytes[0] -eq 0x7B) 'it starts with "{": UTF-8 without a byte-order mark'
        $json = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
        Check ($null -ne $json) 'it parses as JSON'
        $ids = '{61c54bbd-c2c6-5271-96e7-009a87ff44bf}', '{0caa0dad-35be-5f56-a8ff-afceeeaa6101}', '{574e775e-4f2a-5b96-ac1e-a2962a402336}', '{b453ae62-4e3d-5e58-b989-0a998ec441b8}'
        Check ((@($json.profiles | ForEach-Object updates) -join '|') -eq ($ids -join '|')) 'it has the four profile updates (Windows PowerShell, Command Prompt, PowerShell 7, Azure Cloud Shell)'
        $right = @($json.profiles | Where-Object { $_.colorScheme -eq 'Forest Focus' -and $_.useAcrylic -eq $true -and $_.opacity -eq 86 -and $_.padding -is [string] -and $_.padding -eq '14' -and @($_.PSObject.Properties).Count -eq 5 })
        Check ($right.Count -eq 4) 'each sets colorScheme, useAcrylic true, opacity 86 and padding "14", and nothing else'
        $scheme = @($json.schemes)
        $colours = 'background', 'foreground', 'cursorColor', 'selectionBackground', 'black', 'red', 'green', 'yellow', 'blue', 'purple', 'cyan', 'white', 'brightBlack', 'brightRed', 'brightGreen', 'brightYellow', 'brightBlue', 'brightPurple', 'brightCyan', 'brightWhite'
        $complete = $scheme.Count -eq 1 -and $scheme[0].name -eq 'Forest Focus' -and @($scheme[0].PSObject.Properties).Count -eq 21
        foreach ($c in $colours) { if ($scheme[0].$c -notmatch '^#[0-9A-F]{6}$') { $complete = $false } }
        Check $complete 'it has one complete scheme "Forest Focus": its name and all 20 colours'
        Check ((Get-Reg $b $u 'TerminalLook') -eq 1) 'registry: TerminalLook 1'
        Check ((Get-Names "$($b.Local)\Microsoft\Windows Terminal") -eq 'Fragments' -and (Get-Names "$($b.Local)\Microsoft\Windows Terminal\Fragments") -eq 'ForestFocus') 'nothing else was made in the Terminal''s folder (its settings file is never touched)'
        $b = New-Sandbox 'd2'
        $r = Setup $b '/nolaunch', '/terminal'
        Check ($r.Code -eq 0 -and -not (Test-Path "$($b.Local)\Microsoft") -and (Get-Reg $b $u 'TerminalLook') -eq 0) 'without Windows Terminal on the PC, /terminal writes nothing'
    }

    Section 'A folder with spaces and non-English letters (/dir=), and the uninstaller started from inside it' {
        $b = New-Sandbox 'e'
        $dir = "$($b.Root)\Meine Programme $([char]0xE4)$([char]0xF6)$([char]0xFC)\$([char]0x416)$([char]0x4E2D) Fokus"
        $r = Setup $b '/nolaunch', "/dir=$dir"
        Check ($r.Code -eq 0 -and (Test-Install $dir)) 'installed into "Meine Programme (a, o, u with dots)\(a Cyrillic and a Chinese letter) Fokus"'
        Check ((Get-Reg $b $u 'InstallLocation') -eq $dir) 'registry: InstallLocation is that folder'
        Check ((Get-Reg $b 'Run' 'ForestFocus') -eq "`"$dir\ForestFocus.exe`" --startup") 'the Run value names it, in quotes'
        $link = Get-Shortcut $b.Link
        Check ($link -and $link.TargetPath -eq "$dir\ForestFocus.exe") 'the shortcut points into it'
        Check (-not (Test-Path $b.Dir)) 'the usual folder was not made'
        Check ((Get-Reg $b $u 'QuietUninstallString') -eq "`"$dir\Uninstall Forest Focus.exe`" /silent") 'registry: QuietUninstallString names the uninstaller in it'
        $r = Uninstall $b @() "$dir\Uninstall Forest Focus.exe"
        Check ($r.Code -eq 0) "the uninstaller in that folder hands over to a copy of itself and ends with 0 (got $($r.Code))"
        Check (Wait-Until { -not (Test-Path -LiteralPath $dir) -and -not (Test-Key $b $u) } 30) 'the copy removes the files, the folder and the entry'
        Check (-not (Test-Path $b.Link) -and $null -eq (Get-Reg $b 'Run' 'ForestFocus')) 'the shortcut and the Run value are gone'
        Check ($r.Out -match 'Forest Focus was removed') "the copy's last line reaches whoever started the uninstaller: $($r.Out)"
    }

    # ========================================================================================== update
    Section 'Update over an install' {
        $b = New-Sandbox 'f'
        Add-WindowsTerminal $b
        $r = Setup $b '/nolaunch', '/terminal'
        Check ($r.Code -eq 0 -and (Test-Install $b.Dir)) 'the first install, with Terminal colours'
        # what the user and an older version would have left
        New-Item -ItemType Directory -Force "$($b.Data)\notes" | Out-Null
        [IO.File]::WriteAllText("$($b.Data)\settings.json", '{"theme":"forest","planted":true}')
        [IO.File]::WriteAllText("$($b.Data)\stats.json", '{"days":[1,2,3]}')
        [IO.File]::WriteAllText("$($b.Data)\notes\today.txt", 'a note')
        $data = { ((Get-Listing $b.Data -Deep) -join "`n") + (Get-Sha "$($b.Data)\settings.json") + (Get-Sha "$($b.Data)\stats.json") + (Get-Sha "$($b.Data)\notes\today.txt") }
        $dataBefore = & $data
        [IO.File]::WriteAllText("$($b.Dir)\OldHelper.dll", 'a file of the older version')
        [IO.File]::WriteAllText("$($b.Dir)\OldHelper.dll.ffold", 'left over')
        [IO.File]::WriteAllText("$($b.Dir)\my own notes.txt", 'not from Setup')
        [IO.File]::WriteAllText("$($b.Dir)\ForestFocus.exe.config", 'the older version of this file')
        Set-Reg $b $u 'Files' ([string[]]($files + 'OldHelper.dll')) 'MultiString'
        Set-Reg $b $u 'DisplayVersion' '0.9.0.0' 'String'

        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 0 -and $r.Out -eq "$upToDate | $startMenuHint") "it is an update: $($r.Out)"
        Check (Test-Install $b.Dir @('my own notes.txt')) 'every file is the new one; a file somebody else put there stays; nothing temporary is left'
        Check (-not (Test-Path "$($b.Dir)\OldHelper.dll") -and -not (Test-Path "$($b.Dir)\OldHelper.dll.ffold")) 'an obsolete file from the old list is removed, with its leftover'
        $list = Get-Reg $b $u 'Files'
        Check (($list -join '|') -eq ($files -join '|') -and (Get-Reg $b $u 'DisplayVersion') -eq $version) 'registry: the new list and the new version'
        Check ((& $data) -eq $dataBefore) 'the data folder is untouched (names, sizes, times and content of the planted files)'
        Check ((Get-Reg $b 'Run' 'ForestFocus') -eq "`"$($b.Dir)\ForestFocus.exe`" --startup" -and (Test-Path $b.Fragment) -and (Get-Reg $b $u 'TerminalLook') -eq 1) 'no switch given: start with Windows stays on, the Terminal colours stay on'

        Remove-RegValue $b 'Run' 'ForestFocus'   # as the app's own switch "Launch at Windows sign-in" does when it is turned off
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 0 -and $null -eq (Get-Reg $b 'Run' 'ForestFocus')) 'no switch given: start with Windows stays off'

        Set-Reg $b 'Run' 'ForestFocus' "`"$($b.Dir)\ForestFocus.exe`" --startup" 'String'
        Set-Reg $b $approved 'ForestFocus' $disabled 'Binary'
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 0 -and $null -ne (Get-Reg $b 'Run' 'ForestFocus') -and $null -ne (Get-Reg $b $approved 'ForestFocus')) 'no switch given: an entry that Task Manager has disabled stays exactly as it is'
        $r = Setup $b '/nolaunch', '/autostart'
        Check ($r.Code -eq 0 -and $null -ne (Get-Reg $b 'Run' 'ForestFocus') -and $null -eq (Get-Reg $b $approved 'ForestFocus')) '/autostart: it is on again, the "disabled" mark is gone'

        $r = Setup $b '/nolaunch', '/noautostart', '/noterminal'
        Check ($r.Code -eq 0 -and $null -eq (Get-Reg $b 'Run' 'ForestFocus')) '/noautostart on an update: the Run value is deleted'
        Check (-not (Test-Path (Split-Path $b.Fragment -Parent)) -and (Get-Reg $b $u 'TerminalLook') -eq 0) '/noterminal on an update: the fragment file and its folder are removed'

        $r = Setup $b '/nolaunch', "/dir=$($b.Root)\Elsewhere"
        Check ($r.Code -eq 0 -and (Get-Reg $b $u 'InstallLocation') -eq $b.Dir -and -not (Test-Path "$($b.Root)\Elsewhere")) 'an update stays in its folder, whatever /dir says'
        Check ((& $data) -eq $dataBefore) 'after six updates the data folder is still untouched'
    }

    # ========================================================================================== a running app
    Section 'A running Forest Focus is asked to close (a stand-in with the /instance suffix)' {
        $b = New-Sandbox 'g'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        $app = Start-StandIn (Copy-StandIn "$($b.Root)\Another Folder") $b.Instance
        $r = Setup $b "/instance=$($b.Instance)"
        Check ($r.Code -eq 0 -and $r.Out -eq "$upToDate | $sproutHint") "the update went through: $($r.Out)"
        Check ($app.WaitForExit(3000) -and $app.ExitCode -eq 0) 'the stand-in ended by itself when it was asked (its exit code is 0)'
        Check ($r.Seconds -lt 9) ("Setup took {0:0.0} s: no waiting for a copy that closes when asked" -f $r.Seconds)
        Check ((Get-Text $b.Log) -match 'Closing the running Forest Focus') 'the log says that it was closed'
        Check ((Get-Text $b.Launches).Trim() -eq "`"$($b.Dir)\ForestFocus.exe`"") 'afterwards the new version is started'
    }

    Section 'A copy in the install folder that ignores the signal is ended after the wait' {
        $b = New-Sandbox 'h'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        $app = Start-StandIn (Copy-StandIn $b.Dir) $b.Instance -Deaf   # the stand-in is now the "ForestFocus.exe" of the install folder
        $r = Setup $b '/nolaunch', "/instance=$($b.Instance)"
        Check ($r.Code -eq 0 -and $r.Out -eq "$upToDate | $startMenuHint") "the update went through: $($r.Out)"
        Check ($app.WaitForExit(3000) -and $app.ExitCode -eq 1) 'the stand-in was ended (its exit code is 1)'
        Check ($r.Seconds -ge 10 -and $r.Seconds -lt 20) ("Setup took {0:0.0} s: the copy was given its 10 seconds first" -f $r.Seconds)
        Check ((Get-Text $b.Log) -match 'It did not close by itself and was ended') 'the log says so'
        Check (Test-Install $b.Dir) 'the files are the payload again'
    }

    Section 'A copy from another folder that ignores the signal is left alone; a second Setup meanwhile just closes' {
        $b = New-Sandbox 'i'
        $app = Start-StandIn (Copy-StandIn "$($b.Root)\Another Folder") $b.Instance -Deaf
        $first = Start-Exe $setupExe (Get-SandboxArguments $b @("/instance=$($b.Instance)"))
        Start-Sleep -Seconds 3
        $second = Setup $b '/nolaunch', "/instance=$($b.Instance)"
        Check ($second.Code -eq 2 -and $second.Out -eq 'Setup or Uninstall is already running.') "a second Setup while the first is at work: exit code 2 (got $($second.Code): $($second.Out))"
        $second = Uninstall $b "/instance=$($b.Instance)"
        Check ($second.Code -eq 2) "an Uninstall while Setup is at work: exit code 2 (got $($second.Code))"
        $r = Wait-Exe $first
        Check ($r.Code -eq 0 -and (Test-Install $b.Dir)) 'the install went through'
        Check (-not $app.HasExited) 'the stand-in from the other folder is still running'
        Check ($r.Out -eq "$done | $startMenuHint | Close the old Forest Focus first: it is still running from another folder.") "the last line says that the old copy has to be closed: $($r.Out)"
        Check (-not (Test-Path $b.Launches)) 'the new copy was not started (the old one still holds the one-copy mark)'
        Check ($r.Seconds -ge 10 -and $r.Seconds -lt 20) ("Setup took {0:0.0} s: the old copy was given its 10 seconds" -f $r.Seconds)
        Check ((Get-Text $b.Log) -match 'A copy from another folder is still running; it is left alone') 'the log says so'
        Stop-StandIn $app
    }

    # ========================================================================================== failures
    Section 'A failed update leaves the old version complete' {
        $b = New-Sandbox 'j'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        [IO.File]::WriteAllText("$($b.Dir)\ForestFocus.exe.config", 'the older version of this file')
        [IO.File]::WriteAllText("$($b.Dir)\THIRD-PARTY-NOTICES.txt", 'the older version of this file')
        Set-Reg $b $u 'DisplayVersion' '0.9.0.0' 'String'
        $state = { (@($files | ForEach-Object { Get-Sha "$($b.Dir)\$_" }) -join '|') + (Get-Names $b.Dir) + (Get-RegDump $b $u) + (Get-RegDump $b 'Run') + (Get-Sha $b.Link) }
        $stateBefore = & $state
        $lock = [IO.File]::Open("$($b.Dir)\Microsoft.Web.WebView2.Wpf.dll", 'Open', 'Read', 'Read')   # it can be read, but not replaced
        try { $r = Setup $b '/nolaunch' } finally { $lock.Dispose() }
        Check ($r.Code -eq 1) "exit code 1 (got $($r.Code))"
        Check ($r.Out -eq 'Setup could not finish | A file is in use by another program: Microsoft.Web.WebView2.Wpf.dll | Nothing was changed.') "the reason in plain words: $($r.Out)"
        Check ((& $state) -eq $stateBefore) 'every file of the old version is back in its place, no temporary file is left, and the Installed apps entry, the Run value and the shortcut are as they were'
        $log = Get-Text $b.Log
        Check ($log -match 'Putting everything back' -and $log -match 'IOException') 'the technical text of the error is in the log (and only there)'
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 0 -and (Test-Install $b.Dir) -and (Get-Reg $b $u 'DisplayVersion') -eq $version) 'once the file is free, the update simply works'

        # the failure comes late: every new file is in its place already when the Start menu shortcut cannot be written
        [IO.File]::WriteAllText("$($b.Dir)\ForestFocus.exe.config", 'the older version of this file')
        Set-Reg $b $u 'DisplayVersion' '0.9.0.0' 'String'
        [IO.File]::Delete($b.Link)
        New-Item -ItemType Directory -Force $b.Link | Out-Null   # a folder where the shortcut has to be written
        $late = { (@($files | ForEach-Object { Get-Sha "$($b.Dir)\$_" }) -join '|') + (Get-Names $b.Dir) + (Get-RegDump $b $u) + (Get-RegDump $b 'Run') + (Get-Names $b.StartMenu) }
        $lateBefore = & $late
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 1 -and $r.Out -like 'Setup could not finish | * | Nothing was changed.') "the shortcut cannot be written: exit code 1 ($($r.Out))"
        Check ((& $late) -eq $lateBefore) 'the files that were already swapped in are swapped back: the old version is complete, nothing temporary is left, the entry and the Run value are as they were'
        [IO.Directory]::Delete($b.Link, $false)
        Check ((Setup $b '/nolaunch').Code -eq 0 -and (Test-Install $b.Dir) -and (Get-Shortcut $b.Link).TargetPath -eq "$($b.Dir)\ForestFocus.exe") 'and once the way is free, the update works and the shortcut is back'

        # as if Setup had been ended (power cut, Task Manager) after it wrote its temporary files and before it swapped them in
        foreach ($f in $files) { [IO.File]::WriteAllText("$($b.Dir)\$f.ffnew", 'half written') }
        Check (@($files | Where-Object { (Get-Sha "$($b.Dir)\$_") -ne $payload[$_] }).Count -eq 0) 'a Setup that was ended before the swap leaves the version that was there complete (only temporary files lie next to it)'
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 0 -and (Test-Install $b.Dir)) 'the next Setup goes through and clears the temporary files away'

        $app = Start-StandIn (Copy-StandIn $b.Dir) $b.Instance   # now a "version" is running from the install folder
        $old = Get-Sha "$($b.Dir)\ForestFocus.exe"
        $lock = [IO.File]::Open("$($b.Dir)\WebView2Loader.dll", 'Open', 'Read', 'Read')
        try { $r = Setup $b "/instance=$($b.Instance)" } finally { $lock.Dispose() }
        Check ($r.Code -eq 1 -and $app.WaitForExit(3000) -and $app.ExitCode -eq 0) 'the same while the app runs from that folder: it is asked to close, then the update fails'
        Check ((Get-Sha "$($b.Dir)\ForestFocus.exe") -eq $old -and (Get-Text $b.Launches).Trim() -eq "`"$($b.Dir)\ForestFocus.exe`"" -and (Get-Text $b.Log) -match 'Starting the version that was there before') 'the version that was there is back and is started again, and the log says so'
    }

    Section 'A failed fresh install leaves nothing behind' {
        $b = New-Sandbox 'k'
        New-Item -ItemType Directory -Force "$($b.Dir)\WebView2Loader.dll.ffnew" | Out-Null   # a folder where a file has to be written
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 1 -and $r.Out -like 'Setup could not finish | Windows does not allow writing to this folder: * | Nothing was changed.') "exit code 1 (got $($r.Code)), and a plain sentence"
        Check ((Get-Names $b.Dir) -eq 'WebView2Loader.dll.ffnew') 'none of its files is left in the folder'
        Check (-not (Test-Key $b $u) -and -not (Test-Key $b 'Run') -and -not (Test-Path $b.StartMenu)) 'no Installed apps entry, no Run value, no shortcut'
        $b = New-Sandbox 'k2'
        [IO.File]::WriteAllText("$($b.Root)\in the way.txt", 'a file')
        $r = Setup $b '/nolaunch', "/dir=$($b.Root)\in the way.txt\ForestFocus"
        Check ($r.Code -eq 1 -and $r.Out -like 'Setup could not finish | This folder cannot be used: * | Nothing was changed.') 'a folder that cannot be made (a file is in the way): "This folder cannot be used: ...", exit code 1'
        Check ((Get-Names $b.Root) -eq 'in the way.txt|log.txt' -and -not (Test-Key $b $u)) 'nothing was made'
        $b = New-Sandbox 'k3'
        New-Item -ItemType Directory -Force $b.Link | Out-Null   # the failure comes late: the files are in place when the shortcut cannot be written
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 1 -and $r.Out -like 'Setup could not finish | * | Nothing was changed.') "a fresh install that fails at the shortcut: exit code 1 ($($r.Out))"
        Check (-not (Test-Path $b.Local) -and -not (Test-Key $b $u) -and -not (Test-Key $b 'Run') -and (Get-Names $b.StartMenu) -eq 'Forest Focus.lnk' -and (Test-Path -LiteralPath $b.Link -PathType Container)) 'the files it had already put in place are gone again, with the folders it made; no entry, no Run value'
        $r = Setup $b '/nolaunch', "/dir=$($b.Root)\LocalAppData\ForestFocus\app"
        Check ($r.Code -eq 1 -and $r.Out -like 'Setup could not finish | This folder cannot be used: *' -and -not (Test-Path $b.Local)) 'the data folder is refused as a place for the program'
    }

    # ========================================================================================== uninstall
    Section 'Uninstall' {
        $b = New-Sandbox 'l'
        Add-WindowsTerminal $b
        Check ((Setup $b '/nolaunch', '/terminal').Code -eq 0) 'installed, with Terminal colours'
        New-Item -ItemType Directory -Force "$($b.Data)\lyrics" | Out-Null
        [IO.File]::WriteAllText("$($b.Data)\settings.json", '{"planted":true}')
        [IO.File]::WriteAllText("$($b.Data)\lyrics\song.txt", 'la la')
        $dataBefore = (Get-Listing $b.Data -Deep) -join "`n"
        $r = Uninstall $b @()
        Check ($r.Code -eq 0) "exit code 0 (got $($r.Code))"
        Check ($r.Out -eq 'Forest Focus was removed | Your settings and statistics are kept in case you install it again.') "one line says what happened: $($r.Out)"
        Check (-not (Test-Path $b.Dir)) 'every file is gone, and the folder with them'
        Check (-not (Test-Path $b.Link)) 'the Start menu shortcut is gone'
        Check ($null -eq (Get-Reg $b 'Run' 'ForestFocus')) 'the Run value is gone'
        Check (-not (Test-Key $b $u)) 'the Installed apps entry is gone'
        Check (-not (Test-Path (Split-Path $b.Fragment -Parent))) 'the Terminal fragment and its folder are gone'
        Check (((Get-Listing $b.Data -Deep) -join "`n") -eq $dataBefore) 'the data folder is still there, untouched'
        $r = Uninstall $b @()
        Check ($r.Code -eq 0 -and $r.Out -eq 'Forest Focus is not installed | There is nothing to remove on this PC.') "uninstall when nothing is installed: exit code 0 ($($r.Out))"
        Check (((Get-Listing $b.Data -Deep) -join "`n") -eq $dataBefore) '... and the data is still there'
    }

    Section 'Uninstall with /deletedata' {
        $b = New-Sandbox 'm'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        New-Item -ItemType Directory -Force "$($b.Data)\lyrics\deep", "$($b.Data)\EBWebView\Default" | Out-Null
        [IO.File]::WriteAllText("$($b.Data)\settings.json", '{}')
        [IO.File]::WriteAllText("$($b.Data)\lyrics\deep\song.txt", 'la la')
        [IO.File]::WriteAllText("$($b.Data)\EBWebView\Default\Cookies", 'x')
        (Get-Item -LiteralPath "$($b.Data)\settings.json").IsReadOnly = $true
        [IO.File]::WriteAllText("$($b.Local)\Neighbour.txt", 'next to the data folder')
        $r = Uninstall $b '/deletedata'
        Check ($r.Code -eq 0 -and $r.Out -eq 'Forest Focus was removed | Your settings and statistics were deleted too.') "removed with the data: $($r.Out)"
        Check (-not (Test-Path $b.Data)) 'the data folder is gone (also a write-protected file and folders in folders)'
        Check ((Get-Names $b.Local) -eq 'Neighbour.txt|Programs') 'what lies next to the data folder is still there'

        $b = New-Sandbox 'm2'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed again'
        New-Item -ItemType Directory -Force "$($b.Data)\lyrics" | Out-Null
        [IO.File]::WriteAllText("$($b.Data)\stats.json", '{}')
        [IO.File]::WriteAllText("$($b.Data)\lyrics\song.txt", 'la la')
        $lock = [IO.File]::Open("$($b.Data)\lyrics\song.txt", 'Open', 'Read', 'Read')   # another program is using one of the files
        try { $r = Uninstall $b '/deletedata' } finally { $lock.Dispose() }
        Check ($r.Code -eq 1 -and $r.Out -eq 'Forest Focus was removed | Some of your settings and statistics could not be deleted: another program is using them.') "a data file is in use: the program is removed, the line says what is left, exit code 1 ($($r.Out))"
        Check (-not (Test-Path $b.Dir) -and (Get-Names $b.Data) -eq 'lyrics' -and (Get-Text $b.Log) -match 'Could not delete .*song\.txt') 'only that file and its folder are left, and the log names it'
    }

    Section 'Uninstall with /deletedata when the data folder is a junction, or has one inside' {
        $b = New-Sandbox 'n'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        New-Item -ItemType Directory -Force "$($b.Root)\Real Data\sub" | Out-Null
        [IO.File]::WriteAllText("$($b.Root)\Real Data\stats.json", 'months of statistics')
        [IO.File]::WriteAllText("$($b.Root)\Real Data\sub\more.txt", 'more')
        New-Item -ItemType Junction -Path $b.Data -Target "$($b.Root)\Real Data" | Out-Null
        $targetBefore = (Get-Listing "$($b.Root)\Real Data" -Deep) -join "`n"
        $r = Uninstall $b '/deletedata'
        Check ($r.Code -eq 0 -and -not (Test-Path $b.Data)) "the junction is removed (exit code $($r.Code))"
        Check (((Get-Listing "$($b.Root)\Real Data" -Deep) -join "`n") -eq $targetBefore -and (Get-Text "$($b.Root)\Real Data\stats.json") -eq 'months of statistics') 'the folder it pointed to and everything in it survive'

        $b = New-Sandbox 'n2'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed again'
        New-Item -ItemType Directory -Force $b.Data, "$($b.Root)\Other Place" | Out-Null
        [IO.File]::WriteAllText("$($b.Data)\settings.json", '{}')
        [IO.File]::WriteAllText("$($b.Root)\Other Place\keep.txt", 'keep me')
        New-Item -ItemType Junction -Path "$($b.Data)\link" -Target "$($b.Root)\Other Place" | Out-Null
        $r = Uninstall $b '/deletedata'
        Check ($r.Code -eq 0 -and -not (Test-Path $b.Data)) 'a data folder with a junction inside is removed'
        Check ((Get-Text "$($b.Root)\Other Place\keep.txt") -eq 'keep me') 'what the junction inside pointed to survives'
    }

    Section 'Uninstall removes only what is its own' {
        $b = New-Sandbox 'o'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        [IO.File]::WriteAllText("$($b.Dir)\my own notes.txt", 'not from Setup')
        New-Item -ItemType Directory -Force "$($b.Dir)\my folder" | Out-Null
        [IO.File]::WriteAllText("$($b.Dir)\ForestFocus.exe.ffold", 'left over by an interrupted Setup')
        [IO.File]::WriteAllText("$($b.Dir)\WebView2Loader.dll.ffnew", 'left over by an interrupted Setup')
        Set-Reg $b 'Run' 'ForestFocus' '"C:\Somewhere Else\ForestFocus.exe" --startup' 'String'
        Set-Reg $b $approved 'ForestFocus' $enabled 'Binary'
        $other = (New-Object -ComObject WScript.Shell).CreateShortcut($b.Link)   # the shortcut in the test root's Start menu folder now points somewhere else
        $other.TargetPath = "$env:WINDIR\System32\notepad.exe"; $other.Save()
        $r = Uninstall $b @()
        Check ($r.Code -eq 0) "exit code 0 (got $($r.Code))"
        Check ((Get-Names $b.Dir) -eq 'my folder|my own notes.txt') "a file and a folder somebody else put there survive, and so the folder stays ($(Get-Names $b.Dir))"
        Check ((Get-Reg $b 'Run' 'ForestFocus') -eq '"C:\Somewhere Else\ForestFocus.exe" --startup' -and $null -ne (Get-Reg $b $approved 'ForestFocus')) 'a Run value that points somewhere else survives, with its mark'
        Check ((Get-Shortcut $b.Link).TargetPath -like '*\notepad.exe') 'a shortcut of that name that points somewhere else survives'
        Check (-not (Test-Key $b $u)) 'the Installed apps entry is gone'
    }

    Section 'A changed "Files" list in the registry cannot lead out of the install folder' {
        $b = New-Sandbox 'z'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        [IO.File]::WriteAllText("$($b.Local)\Programs\victim.txt", 'next to the install folder')
        [IO.File]::WriteAllText("$($b.Root)\victim.txt", 'somewhere else')
        New-Item -ItemType Directory -Force "$($b.Dir)\sub" | Out-Null
        [IO.File]::WriteAllText("$($b.Dir)\sub\victim.txt", 'in a folder inside it')
        # what another program, or a mistake, could have written: ways up and out, a full path, a drive letter, a
        # file's second stream, patterns, and the names Windows keeps for devices
        $hostile = @('..\victim.txt', '..\..\..\victim.txt', "$($b.Root)\victim.txt", "$($b.Root.Substring(0, 2))victim.txt", 'sub\victim.txt', 'sub/victim.txt',
                     'ForestFocus.exe:stream', '*.txt', '*', '?', '..', '.', ' ', 'NUL', 'CON', 'PRN', 'AUX', 'COM1', 'LPT1', 'nul.txt', 'COM3.dll', 'CONIN$', 'CONOUT$')
        $victims = { (Get-Text "$($b.Local)\Programs\victim.txt") + '|' + (Get-Text "$($b.Root)\victim.txt") + '|' + (Get-Text "$($b.Dir)\sub\victim.txt") }
        $victimsBefore = & $victims
        Set-Reg $b $u 'Files' ([string[]]($files + $hostile)) 'MultiString'
        $r = Setup $b '/nolaunch'
        Check ($r.Code -eq 0 -and $r.Out -eq "$upToDate | $startMenuHint") "an update over such a list goes through: $($r.Out)"
        Check ((& $victims) -eq $victimsBefore -and (Test-Install $b.Dir @('sub'))) 'the update removed nothing: the three files the list points at are untouched'
        Check ((Get-Text $b.Log) -notmatch 'Exception|Could not delete') 'none of these names reached a file call (the log has no error)'
        Set-Reg $b $u 'Files' ([string[]]($hostile + $files)) 'MultiString'
        $r = Uninstall $b @()
        Check ($r.Code -eq 0 -and $r.Out -like 'Forest Focus was removed*') "uninstall over such a list goes through: exit code $($r.Code) ($($r.Out))"
        Check ((& $victims) -eq $victimsBefore) 'uninstall deleted none of the three files either'
        Check ((Get-Names $b.Dir) -eq 'sub' -and -not (Test-Key $b $u)) 'its own files and its entry are gone; the folder stays because somebody else''s folder is in it'
        Check ((Get-Text $b.Log) -notmatch 'Exception|Could not delete') 'and again the log has no error'
    }

    Section 'Uninstall started from inside the install folder (as Windows'' "Installed apps" page does)' {
        $b = New-Sandbox 'p'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        $r = Uninstall $b @() "$($b.Dir)\Uninstall Forest Focus.exe"
        Check ($r.Code -eq 0) "it hands over to a copy in the temporary folder and ends with 0 (got $($r.Code))"
        Check (Wait-Until { -not (Test-Path $b.Dir) -and -not (Test-Key $b $u) } 30) 'the copy finishes the job: files, folder and entry are gone'
        Check (Wait-Until { (Get-Names $b.Temp) -eq '' } 20) ("the copy in the temporary folder is gone, too: {0:0.0} s after the uninstaller in the install folder had ended" -f $r.Tail)
        $log = Get-Text $b.Log
        Check ($log -match 'A copy in the temporary folder goes on from here' -and $log -match 'Forest Focus was removed') 'the log shows both halves'
    }

    Section 'Uninstall: a file that is in use, a running app, a folder without an entry (/dir=)' {
        $b = New-Sandbox 'q'
        Check ((Setup $b '/nolaunch').Code -eq 0) 'installed'
        $state = { (Get-Names $b.Dir) + (Get-RegDump $b $u) + (Get-RegDump $b 'Run') + (Test-Path $b.Link) }
        $stateBefore = & $state
        $lock = [IO.File]::Open("$($b.Dir)\WebView2Loader.dll", 'Open', 'Read', 'Read')
        try { $r = Uninstall $b @() } finally { $lock.Dispose() }
        Check ($r.Code -eq 1 -and $r.Out -eq 'Uninstall could not finish | A file is in use by another program: WebView2Loader.dll | Nothing was changed.') "a file is in use: exit code 1 ($($r.Out))"
        Check ((& $state) -eq $stateBefore) 'then nothing was removed: no half an app is left'
        $app = Start-StandIn (Copy-StandIn $b.Dir) $b.Instance
        $r = Uninstall $b "/instance=$($b.Instance)"
        Check ($r.Code -eq 0 -and $app.WaitForExit(3000) -and $app.ExitCode -eq 0) 'a running copy is asked to close first, then everything is removed'
        Check (-not (Test-Path $b.Dir) -and -not (Test-Key $b $u)) 'the folder and the entry are gone'
        $b = New-Sandbox 'q2'
        $dir = "$($b.Root)\Portable Copy"
        Check ((Setup $b '/nolaunch', "/dir=$dir").Code -eq 0) 'installed into a folder of its own'
        Remove-RegKey $b $u   # in the test's own branch: as if the entry had been lost
        $r = Uninstall $b @()
        Check ($r.Code -eq 0 -and $r.Out -like 'Forest Focus is not installed*' -and (Test-Install $dir)) 'without an entry and without /dir nothing is removed'
        $r = Uninstall $b "/dir=$dir"
        Check ($r.Code -eq 0 -and -not (Test-Path $dir)) 'with /dir= the folder is removed'
        Check (-not (Test-Path $b.Link) -and $null -eq (Get-Reg $b 'Run' 'ForestFocus')) 'its shortcut and its Run value are gone as well'
    }

    # ========================================================================================== TopLeaf
    Section 'TopLeaf (the carried setup file is written and "called", never run)' {
        if (-not $carriesTopLeaf) { Skip 'this Setup carries no TopLeaf setup: these checks need a build with -TopLeafSetup or -StandInTopLeaf'; return }
        $b = New-Sandbox 'r'
        $r = Setup $b '/topleaf'
        Check ($r.Code -eq 0 -and $r.Out -eq "$done | $sproutHint") "installed with /topleaf: $($r.Out)"
        $line = Get-Lines $b.Calls
        $expected = '^"' + [regex]::Escape($b.Temp) + '\\ForestFocus-setup-[0-9a-f]{8}\\TopLeaf-Setup\.exe" /silent /nolaunch /startup$'
        Check ($line.Count -eq 1 -and $line[0] -match $expected) 'TopLeaf''s setup was "called" once, from a new folder under the temporary folder, with /silent /nolaunch /startup'
        Check ((Get-Reg $b $u 'TopLeafBySetup') -eq 1 -and (Test-Key $b 'Uninstall\TopLeaf')) 'registry: TopLeafBySetup 1, and TopLeaf''s (redirected) key exists'
        Check ((Get-Names $b.Temp) -eq '') 'the temporary copy of the carried file is deleted, and its folder'
        $started = Get-Lines $b.Launches
        Check ($started.Count -eq 2 -and $started[0] -eq "`"$($b.Local)\Programs\TopLeaf\TopLeaf.exe`"" -and $started[1] -eq "`"$($b.Dir)\ForestFocus.exe`"") 'TopLeaf.exe from its InstallLocation and then Forest Focus are "started"'

        $r = Setup $b '/nolaunch', '/topleaf'
        Check ($r.Code -eq 0 -and (Get-Lines $b.Calls).Count -eq 1 -and (Get-Reg $b $u 'TopLeafBySetup') -eq 1) 'an update with /topleaf while TopLeaf is installed: not called again, and still remembered'
        $r = Uninstall $b @()
        $line = Get-Lines $b.Calls
        Check ($r.Code -eq 0 -and $line.Count -eq 2 -and $line[1] -eq "`"$($b.Local)\Programs\TopLeaf\Uninstall TopLeaf.exe`" /uninstall /silent /keepsettings") 'uninstall "calls" the QuietUninstallString of TopLeaf''s own key, with /keepsettings: TopLeaf''s settings stay, like ours'
        Check (-not (Test-Key $b 'Uninstall\TopLeaf')) 'TopLeaf''s (redirected) key is gone'

        $b = New-Sandbox 'r2'
        $r = Setup $b '/nolaunch', '/topleaf', '/noautostart'
        Check ($r.Code -eq 0 -and (Get-Lines $b.Calls)[0] -match '" /silent /nolaunch$' -and -not (Test-Path $b.Launches)) 'with /noautostart TopLeaf''s setup is called without /startup; with /nolaunch nothing is started'
        $r = Uninstall $b '/keeptopleaf'
        Check ($r.Code -eq 0 -and (Get-Lines $b.Calls).Count -eq 1 -and (Test-Key $b 'Uninstall\TopLeaf')) '/keeptopleaf: TopLeaf''s uninstaller is not called, its key stays'

        $b = New-Sandbox 'r5'
        Check ((Setup $b '/nolaunch', '/topleaf').Code -eq 0) 'installed with TopLeaf once more'
        $r = Uninstall $b '/deletedata'
        $line = Get-Lines $b.Calls
        Check ($r.Code -eq 0 -and $line.Count -eq 2 -and $line[1] -eq "`"$($b.Local)\Programs\TopLeaf\Uninstall TopLeaf.exe`" /uninstall /silent") 'with /deletedata TopLeaf''s uninstaller is called as its key says (it then deletes its own settings too)'

        $b = New-Sandbox 'r3'
        Set-Reg $b 'Uninstall\TopLeaf' 'DisplayName' 'TopLeaf' 'String'
        $r = Setup $b '/nolaunch', '/topleaf'
        Check ($r.Code -eq 0 -and -not (Test-Path $b.Calls) -and (Get-Reg $b $u 'TopLeafBySetup') -eq 0) 'TopLeaf is installed already: its setup is not called, and it does not count as added by Setup'
        $r = Uninstall $b @()
        Check ($r.Code -eq 0 -and -not (Test-Path $b.Calls) -and (Test-Key $b 'Uninstall\TopLeaf')) '... and Uninstall leaves that TopLeaf alone'

        $b = New-Sandbox 'r4'
        New-Marker "$($b.Root)\topleaf-fails.txt"   # the stand-in for TopLeaf's setup "fails"
        $r = Setup $b '/nolaunch', '/topleaf'
        Check ($r.Code -eq 0 -and $r.Out -eq "$done | $startMenuHint | TopLeaf could not be added. You can install it later.") "TopLeaf's setup fails: Forest Focus is installed all the same, and the last line says so: $($r.Out)"
        Check ((Test-Install $b.Dir) -and (Get-Reg $b $u 'TopLeafBySetup') -eq 0 -and (Get-Names $b.Temp) -eq '') 'installed, TopLeafBySetup 0, nothing left in the temporary folder'
    }

    Section 'Without a carried TopLeaf setup the option does not exist' {
        $plain = $null
        if (-not $carriesTopLeaf) { $plain = $setupExe }
        elseif ($PlainDir) { $plain = Join-Path (Resolve-Path -LiteralPath $PlainDir).Path 'Forest Focus Setup.exe' }
        if (-not $plain) { Skip 'the Setup under test carries a TopLeaf setup: give -PlainDir with a Setup that was built without one'; return }
        if ((Read-Carried $plain).ContainsKey('carried.TopLeaf-Setup.exe')) { Check $false "the Setup in -PlainDir carries a TopLeaf setup: $plain"; return }
        $b = New-Sandbox 's'
        $r = Setup $b @('/nolaunch', '/topleaf') $plain
        Check ($r.Code -eq 0 -and $r.Out -eq "$done | $startMenuHint") "/topleaf is accepted and does nothing: $($r.Out)"
        Check (-not (Test-Path $b.Calls) -and (Get-Reg $b $u 'TopLeafBySetup') -eq 0 -and -not (Test-Path $b.Temp)) 'nothing was called or unpacked'
        $b = New-Sandbox 's2'
        $r = Invoke-Exe $plain @("/testroot=$($b.Root)", "/snapshot=$($b.Root)\pictures", '/drive=Add TopLeaf', '/nolaunch', "/log=$($b.Log)")
        $drive = Get-Text "$($b.Root)\pictures\drive.txt"
        Check ($r.Code -eq 0 -and $drive -match 'click Add TopLeaf: not found' -and $drive -match 'click Install: ok') 'the window (built off-screen) has no "Add TopLeaf" switch'
    }

    # ========================================================================================== the window, off-screen
    Section 'The window, built off-screen and never shown (/snapshot with /drive): its switches and its button do the work' {
        $b = New-Sandbox 'v'
        Add-WindowsTerminal $b
        $pictures = "$($b.Root)\pictures"
        $r = Invoke-Exe $setupExe @("/testroot=$($b.Root)", "/snapshot=$pictures", '/drive=Start with Windows|Forest colours in Windows Terminal', '/nolaunch', "/log=$($b.Log)")
        $drive = Get-Text "$pictures\drive.txt"
        Check ($r.Code -eq 0 -and $drive -match 'click Start with Windows: ok' -and $drive -match 'click Forest colours in Windows Terminal: ok' -and $drive -match 'click Install: ok' -and $drive -match 'exit code 0') "Setup: two switches are flipped and Install is pressed (exit code $($r.Code))"
        Check ((Test-Install $b.Dir) -and $null -eq (Get-Reg $b 'Run' 'ForestFocus') -and (Test-Path $b.Fragment)) 'installed as the switches said: start with Windows off, Terminal colours on'
        Check ((Get-Names $pictures) -eq 'drive-1-first.png|drive-2-chosen.png|drive-3-last.png|drive.txt') 'the first page, the chosen switches and the last page were drawn'
        # the update a friend does with the next zip: double-click, press Update, change nothing
        $pictures = "$($b.Root)\pictures-update"
        $r = Invoke-Exe $setupExe @("/testroot=$($b.Root)", "/snapshot=$pictures", '/drive', '/nolaunch', "/log=$($b.Log)")
        $drive = Get-Text "$pictures\drive.txt"
        Check ($r.Code -eq 0 -and $drive -match 'click Update: ok' -and $drive -match 'exit code 0') "Setup again, nothing flipped, Update pressed (exit code $($r.Code))"
        Check ((Test-Install $b.Dir) -and $null -eq (Get-Reg $b 'Run' 'ForestFocus') -and (Test-Path $b.Fragment) -and (Get-Reg $b $u 'TerminalLook') -eq 1) 'the update through the window keeps what was chosen: start with Windows is still off, the Terminal colours are still on'
        Set-Reg $b 'Run' 'ForestFocus' "`"$($b.Dir)\ForestFocus.exe`" --startup" 'String'
        Set-Reg $b $approved 'ForestFocus' $disabled 'Binary'   # switched off in Windows' own list of startup apps
        $r = Invoke-Exe $setupExe @("/testroot=$($b.Root)", "/snapshot=$pictures-2", '/drive', '/nolaunch', "/log=$($b.Log)")
        $mark = Get-Reg $b $approved 'ForestFocus'
        Check ($r.Code -eq 0 -and $null -ne $mark -and (Get-Hex $mark) -eq (Get-Hex $disabled) -and $null -ne (Get-Reg $b 'Run' 'ForestFocus')) 'and an entry that was switched off in Windows'' startup list stays switched off through the window too'
        Remove-RegValue $b 'Run' 'ForestFocus'; Remove-RegValue $b $approved 'ForestFocus'
        New-Item -ItemType Directory -Force $b.Data | Out-Null
        [IO.File]::WriteAllText("$($b.Data)\settings.json", '{}')
        [IO.File]::WriteAllText("$($b.Local)\Neighbour.txt", 'next to the data folder')
        $pictures = "$($b.Root)\pictures-uninstall"
        $r = Invoke-Exe $uninstallExe @("/testroot=$($b.Root)", "/snapshot=$pictures", '/drive=Also delete my settings, statistics and notes', "/log=$($b.Log)")
        $drive = Get-Text "$pictures\drive.txt"
        Check ($r.Code -eq 0 -and $drive -match 'click Also delete my settings, statistics and notes: ok' -and $drive -match 'click Remove: ok' -and $drive -match 'exit code 0') "Uninstall: the switch is flipped and Remove is pressed (exit code $($r.Code))"
        Check (-not (Test-Path $b.Dir) -and -not (Test-Path $b.Data) -and (Test-Path "$($b.Local)\Neighbour.txt")) 'removed, with the data, as the switch said'
        $b = New-Sandbox 'v2'
        $r = Invoke-Exe $uninstallExe @("/testroot=$($b.Root)", "/snapshot=$($b.Root)\pictures", '/drive', "/log=$($b.Log)")
        Check ($r.Code -eq 0 -and (Get-Names "$($b.Root)\pictures") -eq 'drive-1-first.png|drive.txt') 'Uninstall with nothing installed: one page ("not installed"), exit code 0'
    }

    Section 'Every page of both windows can be drawn (/snapshot: it only draws)' {
        $b = New-Sandbox 'w'
        foreach ($program in @(@($setupExe, 'setup', 17), @($uninstallExe, 'uninstall', 12))) {
            $folder = "$($b.Root)\$($program[1])"
            $r = Invoke-Exe $program[0] @("/testroot=$($b.Root)", "/snapshot=$folder")
            $report = Get-Text "$folder\snapshots.txt"
            $count = @(Get-ChildItem -LiteralPath $folder -Filter *.png -ErrorAction SilentlyContinue).Count
            $count10 = @(Get-ChildItem -LiteralPath "$folder\windows10-fonts" -Filter *.png -ErrorAction SilentlyContinue).Count
            Check ($r.Code -eq 0 -and $report -match 'no problem found' -and $count -eq $program[2] -and $count10 -eq $program[2]) "$($program[1]): $count pictures, and $count10 with the fonts of Windows 10; its own check of layout, fonts and icons found no problem"
        }
        Check ((Get-Names $b.Root) -eq 'setup|uninstall') 'drawing made nothing but the pictures'
    }

    # ========================================================================================== mistakes, and the lock of a test build
    Section 'A command line that cannot be followed: one line says why, and nothing is done' {
        $b = New-Sandbox 'y'
        $r = Setup $b '/bogus'
        Check ($r.Code -eq 1 -and $r.Out -eq 'Unknown switch: /bogus') "an unknown switch: exit code 1 ($($r.Out))"
        $r = Setup $b '/autostart', '/noautostart'
        Check ($r.Code -eq 1 -and $r.Out -eq '/autostart and /noautostart cannot be used together') "two switches that contradict each other: exit code 1 ($($r.Out))"
        $r = Setup $b '/nolaunch', '/dir=some\folder'
        Check ($r.Code -eq 1 -and $r.Out -eq '/dir needs a full path that starts with a drive: some\folder') "a folder without a drive: exit code 1 ($($r.Out))"
        $r = Uninstall $b '/nolaunch'
        Check ($r.Code -eq 1 -and $r.Out -eq 'Unknown switch: /nolaunch') "a switch of Setup given to Uninstall: exit code 1 ($($r.Out))"
        Check ((Get-Names $b.Root) -eq '' -and -not (Test-Path "HKCU:\$testBranch\$($b.Id)")) 'nothing was made: no file, no registry key'
    }

    Section 'The lock of a test build' {
        if (-not $testBuild) { Skip 'a release build has no lock; this script never starts it without /testroot'; return }
        foreach ($try in @(@($setupExe, @()), @($setupExe, @('/silent', '/nolaunch')), @($uninstallExe, @('/silent')), @($uninstallExe, @('/silent', '/deletedata')))) {
            $r = Wait-Exe (Start-Exe $try[0] $try[1] -LockProbe)
            Check ($r.Code -eq 3 -and $r.Out -eq 'This is a test build: it only works with /testroot=FOLDER. Nothing was done.') "`"$(Split-Path $try[0] -Leaf)`" $($try[1] -join ' '): exit code 3 and one line that says why"
        }
        $b = New-Sandbox 'x'
        $r = Wait-Exe (Start-Exe $setupExe @("/testroot=$($b.Root)") -LockProbe)
        Check ($r.Code -eq 3 -and $r.Out -like 'This is a test build: it never shows a window.*' -and (Get-Names $b.Root) -eq '') 'with /testroot but without /silent: exit code 3 (a test build never shows a window), nothing was made'
        $r = Invoke-Exe $setupExe @("/testroot=$($b.Root)", '/silent', "/log=$run\outside.txt")
        Check ($r.Code -eq 1 -and -not (Test-Path "$run\outside.txt") -and (Get-Names $b.Root) -eq '') 'a log file outside the test root is refused (exit code 1), nothing was made'
    }

    }
}
finally {
    foreach ($p in $script:standIns) { try { Stop-StandIn $p } catch { } }
}

# ---------------------------------------------------------------------------------------------- tidy up, and the proof
Write-Host ''
Write-Host 'Tidying up'
$branch = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($testBranch, $true)
if ($branch) {
    try { foreach ($box in $script:boxes) { $branch.DeleteSubKeyTree($box.Id, $false) }; $left = $branch.SubKeyCount + $branch.ValueCount } finally { $branch.Dispose() }
    if ($left -eq 0) { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($testBranch, $false) }
}
$mine = @($script:boxes | Where-Object { Test-Path "HKCU:\$testBranch\$($_.Id)" })
Check ($mine.Count -eq 0) "the registry branches of this test under HKCU\$testBranch are deleted"
Check ((Get-TestCopyCount) -eq 0) 'no stand-in of this test is still running'
if ($script:fail -eq 0 -and -not $Keep) {
    $gone = Wait-Until { try { if (Test-Path -LiteralPath $run) { Remove-Tree $run }; $true } catch { $false } } 10
    Check ($gone -and -not (Test-Path -LiteralPath $run)) 'the test root is deleted'
} else { Write-Host "  the test root stays for a look: $run" }

Write-Host ''
Write-Host 'The real places at the end'
[void](Compare-RealPlaces $before 'by the whole test')

Write-Host ''
Write-Host ("Passed checks: $($script:pass)   Failed checks: $($script:fail)   Skipped: $($script:skip)   Notes: $($script:notes)   ({0:0} s)" -f $clock.Elapsed.TotalSeconds)
if ($script:fail -gt 0) { exit 1 }
