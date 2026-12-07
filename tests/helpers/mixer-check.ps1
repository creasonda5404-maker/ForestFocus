# Checks the Tools > Mixer view without ever touching the sound you hear.
#   1. builds a small probe that reads the per-program volumes exactly the way the app does
#   2. starts a SILENT test player (a hidden PowerShell) and changes only ITS volume and mute: first through the
#      probe, then through the app's own Mixer view, drawn far off the screen. Every other change the view would
#      make is only written to its log ("dry").
#   3. puts the test player's volume back (Windows remembers a program's volume) and compares everything else with
#      how it was before
# Needs a staged build first:  powershell -File build.ps1 -OutDir obj/stage
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Split-Path -Parent (Split-Path -Parent $here)
$obj = Join-Path $root 'obj'
$exe = Join-Path $obj 'stage\ForestFocus.exe'
if (-not (Test-Path $exe)) { throw 'build first: powershell -File build.ps1 -OutDir obj/stage' }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = @(Get-ChildItem (Join-Path $root 'src\Core') -Filter *.cs) + @(Get-ChildItem (Join-Path $root 'src\Audio') -Filter *.cs) | ForEach-Object FullName
$src += (Join-Path $root 'src\App\AudioMixer.cs'), (Join-Path $root 'src\App\CoreAudio.cs'), (Join-Path $here 'mixer_probe.cs')
$probe = Join-Path $obj 'mixer_probe.exe'
& $csc /nologo /target:exe /optimize+ /warn:4 /nowarn:649 /codepage:65001 "/out:$probe" /r:System.dll /r:System.Core.dll /r:System.Runtime.Serialization.dll /r:System.Xml.dll @src
if ($LASTEXITCODE -ne 0) { throw 'the probe did not build' }

function Levels { & $probe list | Where-Object { $_ -match 'key=' -and $_ -notmatch 'key=powershell' } | ForEach-Object { $_ -replace '\| playing=.*', '' } }
function Mine { (& $probe list | Where-Object { $_ -match 'key=powershell' }) -join '' }
$before = & $probe list
if ($before -match 'key=powershell') { 'STOPPED: a PowerShell window already plays sound; this check will not touch it.'; exit 2 }
$beforeLevels = @(Levels)
$beforePc = ($before | Select-String 'this PC').Line
$script:fails = 0
function Expect([bool]$ok, [string]$what) { if ($ok) { "  ok    $what" } else { "  FAIL  $what"; $script:fails++ } }
function Run([string]$name, [string]$scenes) {
    $dir = Join-Path $obj $name
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    $p = Start-Process $exe -PassThru -ArgumentList @("--snapshot=`"$dir`"", "--scenes=`"$scenes`"", '--mixer-only=powershell')
    if (-not $p.WaitForExit(90000)) { Stop-Process -Id $p.Id -Force; return 'TIMED OUT' }
    (Get-Content (Join-Path $dir 'snapshots.txt') -Encoding UTF8) -join "`n"
}

$fake = Start-Process powershell -WindowStyle Hidden -PassThru -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$(Join-Path $here 'fake_player.ps1')`"", '-Seconds', '150')
try {
    $seen = $false
    for ($i = 0; $i -lt 40; $i++) { Start-Sleep -Milliseconds 500; if (Mine) { $seen = $true; break } }
    Expect $seen 'the silent test player shows up in the mixer'
    if (-not $seen) { exit 3 }
    $name = [regex]::Match((Mine), 'name=([^|]*?) \|').Groups[1].Value
    "  the mixer calls it: $name"

    'through the probe (the same code the app uses):'
    & $probe set powershell 0.37 | Out-Null;  Expect ((Mine) -match 'level=0\.370 \| muted=False') 'set to 37 %'
    & $probe mute powershell 1 | Out-Null;    Expect ((Mine) -match 'level=0\.370 \| muted=True') 'mute keeps the level'
    & $probe mute powershell 0 | Out-Null;    Expect ((Mine) -match 'level=0\.370 \| muted=False') 'unmute'
    & $probe set powershell 1 | Out-Null;     Expect ((Mine) -match 'level=1\.000 \| muted=False') 'back to 100 %'
    $same = (& $probe master-same) -join ' '
    Expect ($same -match 'unchanged=True') "the PC's own volume can be written (the value it already had was written back)"

    'through the Mixer view itself (off the screen):'
    $log = Run 'snap-mixer1' "tools-mixer,slide:Volume of $name=37,wait:500,click:Mute $name,wait:300,slide:Volume of $name=20,wait:1600,shot:mixer-muted,slide:Volume of everything=30,wait:200,click:Mute everything,wait:1800,shot:mixer-after"
    Expect (-not ($log -match 'not found|FAILED|TIMED OUT|disabled')) 'every step found its control'
    Expect ($log -match 'mixer set powershell level=0\.370\s+mixer set powershell mute=True\s+mixer set powershell level=0\.200') 'the view asked for 37 %, mute, 20 %'
    Expect ($log -match 'mixer dry master level=0\.300\s+mixer dry master mute=True') "moving the PC's own slider was only logged, not done"
    Expect ((Mine) -match 'level=0\.200 \| muted=True') 'Windows agrees: 20 % and muted (turning a muted program down keeps it muted)'
    $log = Run 'snap-mixer2' "tools-mixer,slide:Volume of $name=100,wait:1600,shot:mixer-restored"
    Expect ($log -match 'mixer set powershell level=1\.000 mute=False') 'turning a muted program up also unmutes it'
    Expect ((Mine) -match 'level=1\.000 \| muted=False') 'Windows agrees: 100 % and not muted'
}
finally {
    & $probe set powershell 1 | Out-Null; & $probe mute powershell 0 | Out-Null
    if (-not $fake.HasExited) { Stop-Process -Id $fake.Id -Force }
}
Expect (-not (Compare-Object $beforeLevels @(Levels))) 'every other program has the level and mute it had before'
Expect ((& $probe list | Select-String 'this PC').Line -eq $beforePc) "the PC's own volume is as it was ($beforePc)"
"pictures: $(Join-Path $obj 'snap-mixer1') and $(Join-Path $obj 'snap-mixer2')"
if ($script:fails -gt 0) { "$($script:fails) check(s) FAILED"; exit 1 } else { 'all mixer checks passed' }
