# Builds the two files that are passed on: "Forest Focus Setup.exe" and "Forest Focus Uninstall.exe".
# Same compiler as build.ps1 (the one that ships with Windows); nothing is downloaded, no admin rights.
#   -AppDir PATH        the folder with the built app (default: ..\dist). Build the app first with build.ps1.
#   -OutDir PATH        where the two files go (default: ..\share)
#   -TopLeafSetup PATH  optional: TopLeaf's own setup file to carry along (without it there is no TopLeaf option)
#   -TestOnly           a test build: both programs refuse to do anything without /testroot (exit code 3)
#   -StandInTopLeaf     test builds only: carry the small stand-in from setup\tests in place of TopLeaf's setup
#   -RunTests           also build and run the unit tests of SetupCore.cs
#   -TestsOnly          only the unit tests
# The build ends with an audit, and fails if the audit finds something: see "audit" below.
param([string]$AppDir, [string]$OutDir, [string]$TopLeafSetup, [switch]$TestOnly, [switch]$StandInTopLeaf, [switch]$RunTests, [switch]$TestsOnly)
$ErrorActionPreference = 'Stop'
try { (Get-Process -Id $PID).PriorityClass = 'BelowNormal' } catch { }   # the compiler and the tests inherit this: a build never takes frames from a game in front
$here = $PSScriptRoot
$root = Split-Path $here -Parent
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'
$obj  = Join-Path $root 'obj\setup'
New-Item -ItemType Directory -Force $obj, (Join-Path $obj 'tmp') | Out-Null
$env:TEMP = $env:TMP = (Join-Path $obj 'tmp')   # the compiler's scratch files stay in obj

function Invoke-Csc([string[]]$cscArgs) {
    & $csc @cscArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
}
function Get-Sha256([byte[]]$bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '') } finally { $sha.Dispose() }
}
function Get-ShortPath([string]$path) {
    # for the lists this script prints: a file of this project by its place in the project
    if ($path.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { return $path.Substring($root.Length + 1) }
    return $path
}

# ---- unit tests
if ($RunTests -or $TestsOnly) {
    $testExe = Join-Path $obj 'SetupTests.exe'
    $a = @('/nologo', '/target:exe', '/optimize+', '/warn:4', '/codepage:65001', "/out:$testExe",
           '/r:System.dll', '/r:System.Core.dll', '/r:System.Web.Extensions.dll',
           (Join-Path $here 'SetupCore.cs'), (Join-Path $here 'tests\SetupTests.cs'), (Join-Path $root 'src\Core\Startup.cs'))
    Invoke-Csc $a
    Write-Host "Built $testExe"
    $look = Join-Path $root 'tools\terminal-look.py'
    $targs = @(); if (Test-Path $look) { $targs += "--terminal-look=$look" }
    & $testExe @targs
    if ($LASTEXITCODE -ne 0) { throw 'tests failed' }
}
if ($TestsOnly) { return }

# ---- what goes in
if (-not $AppDir) { $AppDir = Join-Path $root 'dist' }
if (-not $OutDir) { $OutDir = Join-Path $root 'share' }
if (-not (Test-Path $AppDir)) { throw "The app folder does not exist: $AppDir (build the app first: build.ps1)" }
$AppDir = (Resolve-Path $AppDir).Path
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
if ($StandInTopLeaf -and -not $TestOnly) { throw '-StandInTopLeaf is for test builds only (add -TestOnly)' }
if ($StandInTopLeaf -and $TopLeafSetup) { throw 'Use either -TopLeafSetup or -StandInTopLeaf' }

# The payload is exactly these files, and nothing else is ever taken from the app folder (no settings, no
# statistics, and never Spotify's player, which each user gets from Spotify).
$appFiles  = @('ForestFocus.exe', 'ForestFocus.exe.config', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll')
$microsoft = @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll')
foreach ($f in $appFiles) { if (-not (Test-Path (Join-Path $AppDir $f) -PathType Leaf)) { throw "Missing in the app folder: $f" } }
foreach ($f in $microsoft) {
    $sig = Get-AuthenticodeSignature (Join-Path $AppDir $f)
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { throw "$f is not a validly signed Microsoft file" }
}
$notices = Join-Path $here 'THIRD-PARTY-NOTICES.txt'
$styles  = Join-Path $root 'src\App\Styles.xaml'
foreach ($f in $notices, $styles) { if (-not (Test-Path $f -PathType Leaf)) { throw "Missing: $f" } }
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $AppDir 'ForestFocus.exe')).FileVersion
if ($version -notmatch '^\d+(\.\d+){1,3}$') { throw "The app has no usable file version: '$version'" }

# The two windows read the app's own style file while they run, without the app's code next to them. So it may
# only name standard WPF types, and it has to hold the fonts and styles the windows ask for.
$stylesText = [IO.File]::ReadAllText($styles)
if ($stylesText -match 'clr-namespace:|x:Class') { throw "src\App\Styles.xaml names code of the app ($($Matches[0])): Setup and Uninstall cannot load it like that" }
foreach ($key in 'UiFont', 'DisplayFont', 'IconFont', 'Primary', 'Soft', 'Bare', 'Switch') {
    if ($stylesText -notmatch "x:Key=`"$key`"") { throw "src\App\Styles.xaml no longer has '$key', which the Setup and Uninstall windows use" }
}

# ---- the app's icon and version for both programs
$ico = Join-Path $obj 'ForestFocus.ico'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\make-icon.ps1') -Out $ico
if (-not (Test-Path $ico)) { throw 'icon generation failed' }
$versionFile = Join-Path $obj 'AppVersion.g.cs'
[IO.File]::WriteAllText($versionFile, "[assembly: System.Reflection.AssemblyVersion(`"$version`")]`r`n[assembly: System.Reflection.AssemblyFileVersion(`"$version`")]`r`n")

$sources = @(Get-ChildItem $here -Filter *.cs | ForEach-Object FullName) + $versionFile
$common = @('/nologo', '/target:winexe', '/optimize+', '/warn:4', '/platform:anycpu', '/codepage:65001',
            "/win32manifest:$(Join-Path $here 'setup.manifest')", "/win32icon:$ico",
            "/r:$wpf\PresentationCore.dll", "/r:$wpf\PresentationFramework.dll", "/r:$wpf\WindowsBase.dll",
            '/r:System.Xaml.dll', '/r:System.dll', '/r:System.Core.dll')
function Resource([string]$file, [string]$name) {
    if ($file.Contains(',')) { throw "A path with a comma cannot be embedded: $file" }
    return "/resource:$file,$name"
}

# ---- the stand-in for TopLeaf's setup (test builds only): a tiny program that does nothing when started like this
if ($StandInTopLeaf) {
    $TopLeafSetup = Join-Path $obj 'TopLeafStandIn.exe'
    Invoke-Csc @('/nologo', '/target:winexe', '/optimize+', '/warn:4', '/codepage:65001', "/out:$TopLeafSetup", '/r:System.dll', (Join-Path $here 'tests\StandIn.cs'))
}
if ($TopLeafSetup) {
    if (-not (Test-Path $TopLeafSetup -PathType Leaf)) { throw "TopLeaf's setup file does not exist: $TopLeafSetup" }
    $TopLeafSetup = (Resolve-Path $TopLeafSetup).Path
}

# ---- the uninstaller (it also travels inside Setup, as "Uninstall Forest Focus.exe")
$uninstallExe = Join-Path $OutDir 'Forest Focus Uninstall.exe'
$define = if ($TestOnly) { 'UNINSTALLER;TESTONLY' } else { 'UNINSTALLER' }
Invoke-Csc ($common + @("/out:$uninstallExe", "/define:$define", (Resource $styles 'setup.Styles.xaml')) + $sources)
Write-Host "Built $uninstallExe"

# ---- Setup
$setupExe = Join-Path $OutDir 'Forest Focus Setup.exe'
$payload = @()   # served name, file
foreach ($f in $appFiles) { $payload += , @($f, (Join-Path $AppDir $f)) }
$payload += , @('Uninstall Forest Focus.exe', $uninstallExe)
$payload += , @('THIRD-PARTY-NOTICES.txt', $notices)
$res = @((Resource $styles 'setup.Styles.xaml'))
foreach ($p in $payload) { $res += (Resource $p[1] ('payload.' + $p[0].Replace(' ', '_'))) }
if ($TopLeafSetup) { $res += (Resource $TopLeafSetup 'carried.TopLeaf-Setup.exe') }
$a = $common + @("/out:$setupExe") + $res + $sources
if ($TestOnly) { $a += '/define:TESTONLY' }
Invoke-Csc $a
Write-Host "Built $setupExe"

# ---- audit: what is really inside the two files
$problems = New-Object System.Collections.Generic.List[string]
$latin = [Text.Encoding]::GetEncoding(28591)   # one byte = one character, so text searches work on any bytes

function Read-Resources([string]$exe) {
    # Reads the list of embedded resources. The program is only read, never run.
    $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
    $table = [ordered]@{}
    foreach ($n in ($asm.GetManifestResourceNames() | Sort-Object)) {
        $s = $asm.GetManifestResourceStream($n)
        try { $b = New-Object byte[] $s.Length; [void]$s.Read($b, 0, $b.Length); $table[$n] = $b } finally { $s.Dispose() }
    }
    return $table
}
function Find-Personal([string]$label, [string]$text, [bool]$addresses = $true) {
    # $text is the file as one-byte characters. Looks for the terms as plain text and as UTF-16 text.
    $low = $text.ToLowerInvariant()
    $terms = [ordered]@{ ':\Users\' = ':\users\' }
    if ($env:USERNAME -and $env:USERNAME.Length -ge 3) { $terms['the user name'] = $env:USERNAME.ToLowerInvariant() }
    if ($env:COMPUTERNAME -and $env:COMPUTERNAME.Length -ge 3) { $terms['the computer name'] = $env:COMPUTERNAME.ToLowerInvariant() }
    foreach ($k in $terms.Keys) {
        $t = $terms[$k]
        $wide = -join ($t.ToCharArray() | ForEach-Object { "$_`0" })
        if ($low.Contains($t)) { $problems.Add("$label contains $k (as plain text)") }
        if ($low.Contains($wide)) { $problems.Add("$label contains $k (as UTF-16 text)") }
    }
    if (-not $addresses) { return }
    $mail = '[A-Za-z0-9._%+-]{2,40}@[A-Za-z0-9-]{2,30}\.[A-Za-z]{2,10}'
    $mailWide = '(?:[A-Za-z0-9._%+-]\x00){2,40}@\x00(?:[A-Za-z0-9-]\x00){2,30}\.\x00(?:[A-Za-z]\x00){2,10}'
    foreach ($m in [regex]::Matches($text, $mail)) { $problems.Add("$label contains something like an e-mail address: $($m.Value)") }
    foreach ($m in [regex]::Matches($text, $mailWide)) { $problems.Add("$label contains something like an e-mail address (UTF-16): $($m.Value.Replace([string][char]0, ''))") }
    foreach ($m in [regex]::Matches($text, '[A-Za-z]:\\[^\x00-\x1f"<>|]{3,120}\.pdb')) { $problems.Add("$label contains the path of a debug file: $($m.Value)") }
}

Write-Host ''
Write-Host 'Audit'
$setupRes = Read-Resources $setupExe
$uninstallRes = Read-Resources $uninstallExe
$expected = @('setup.Styles.xaml') + @($payload | ForEach-Object { 'payload.' + $_[0].Replace(' ', '_') })
if ($TopLeafSetup) { $expected += 'carried.TopLeaf-Setup.exe' }
$expected = @($expected | Sort-Object)
if ((@($setupRes.Keys) -join '|') -ne ($expected -join '|')) { $problems.Add("Setup's embedded resources are not the expected ones: $(@($setupRes.Keys) -join ', ')") }
if ((@($uninstallRes.Keys) -join '|') -ne 'setup.Styles.xaml') { $problems.Add("Uninstall's embedded resources are not the expected ones: $(@($uninstallRes.Keys) -join ', ')") }
Write-Host ('  {0,-46} {1,9}  {2}' -f 'embedded in Setup', 'bytes', 'same as')
$sources2 = @{ 'setup.Styles.xaml' = $styles }
foreach ($p in $payload) { $sources2['payload.' + $p[0].Replace(' ', '_')] = $p[1] }
if ($TopLeafSetup) { $sources2['carried.TopLeaf-Setup.exe'] = $TopLeafSetup }
foreach ($n in $setupRes.Keys) {
    $same = 'NOT EXPECTED'
    if ($sources2.ContainsKey($n)) {
        $file = $sources2[$n]
        $same = Get-ShortPath $file
        if ((Get-Sha256 $setupRes[$n]) -ne (Get-Sha256 ([IO.File]::ReadAllBytes($file)))) { $same = "DIFFERENT from $same"; $problems.Add("$n is not byte-identical to $file") }
    }
    Write-Host ('  {0,-46} {1,9}  {2}' -f $n, $setupRes[$n].Length, $same)
}
Write-Host ('  {0,-46} {1,9}  {2}' -f 'embedded in Uninstall', 'bytes', 'same as')
foreach ($n in $uninstallRes.Keys) {
    $same = Get-ShortPath $styles
    if ($n -ne 'setup.Styles.xaml' -or (Get-Sha256 $uninstallRes[$n]) -ne (Get-Sha256 ([IO.File]::ReadAllBytes($styles)))) { $same = 'DIFFERENT or not expected'; $problems.Add("Uninstall: $n is not the expected file") }
    Write-Host ('  {0,-46} {1,9}  {2}' -f $n, $uninstallRes[$n].Length, $same)
}

# personal text: the whole of each file. Inside Microsoft's own three files the names and the user path count too,
# but not what looks like an e-mail address or a debug path (those are Microsoft's).
foreach ($exe in $setupExe, $uninstallExe) {
    $label = Split-Path $exe -Leaf
    $text = $latin.GetString([IO.File]::ReadAllBytes($exe))
    foreach ($f in $microsoft) {
        $inner = $latin.GetString([IO.File]::ReadAllBytes((Join-Path $AppDir $f)))
        $at = $text.IndexOf($inner, [StringComparison]::Ordinal)
        if ($at -lt 0) { continue }
        Find-Personal "$label (in Microsoft's $f)" $inner $false
        $text = $text.Remove($at, $inner.Length)
    }
    Find-Personal $label $text
}

# icon, rights and version: of each program itself, so what it carries inside is taken out first
function Get-OwnText([string]$exe, $resources) {
    $text = $latin.GetString([IO.File]::ReadAllBytes($exe))
    foreach ($n in $resources.Keys) {
        $at = $text.IndexOf($latin.GetString($resources[$n]), [StringComparison]::Ordinal)
        if ($at -ge 0) { $text = $text.Remove($at, $resources[$n].Length) }
    }
    return $text
}
$icoBytes = [IO.File]::ReadAllBytes($ico)
$count = [BitConverter]::ToUInt16($icoBytes, 4)
$last = 6 + 16 * ($count - 1)
$size = [BitConverter]::ToInt32($icoBytes, $last + 8); $offset = [BitConverter]::ToInt32($icoBytes, $last + 12)
$biggest = $latin.GetString($icoBytes, $offset, $size)
foreach ($exe in $setupExe, $uninstallExe) {
    $label = Split-Path $exe -Leaf
    $own = Get-OwnText $exe $(if ($exe -eq $setupExe) { $setupRes } else { $uninstallRes })
    if (-not $own.Contains($biggest)) { $problems.Add("$label does not carry the app's icon") }
    if (-not $own.Contains('level="asInvoker"')) { $problems.Add("$label does not say that it runs with the user's own rights (asInvoker)") }
    if ($own -match 'requireAdministrator|highestAvailable') { $problems.Add("$label asks for administrator rights") }
    $v = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    if ($v.FileVersion -ne $version) { $problems.Add("$label has file version '$($v.FileVersion)', the app has '$version'") }
    if ($v.ProductName -ne 'Forest Focus') { $problems.Add("$label has product name '$($v.ProductName)'") }
    if ([bool]$TestOnly -ne ($v.FileDescription -like '*(test build)')) { $problems.Add("$label is marked '$($v.FileDescription)', which does not fit this kind of build") }
    Write-Host ('  {0,-30} {1,9} bytes   version {2}   "{3}"' -f $label, (Get-Item $exe).Length, $v.FileVersion, $v.FileDescription)
}

if ($problems.Count -gt 0) {
    foreach ($p in $problems) { Write-Host "  AUDIT PROBLEM: $p" }
    Remove-Item $setupExe, $uninstallExe -Force -ErrorAction SilentlyContinue   # a file that failed the audit must not be passed on
    throw "The audit found $($problems.Count) problem(s). The two files were deleted."
}
Write-Host '  Audit passed: resources as expected and byte-identical; no user name, computer name, user path, e-mail address or debug path; icon, version and "asInvoker" present.'
$webView = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $AppDir 'Microsoft.Web.WebView2.Core.dll')).FileVersion
if (-not [IO.File]::ReadAllText($notices).Contains("/$webView/")) {
    Write-Host "  NOTE: the WebView2 files are version $webView, and THIRD-PARTY-NOTICES.txt quotes the licence of another version. Look up that version's licence text and bring the notice up to date."
}
if ($TestOnly) { Write-Host '  TEST BUILD: both programs refuse to work without /testroot. Do not pass these files on.' }
else { Write-Host '  RELEASE BUILD: these two files are the ones to pass on.' }
if ($TopLeafSetup) { Write-Host "  TopLeaf's setup is carried along: $TopLeafSetup" } else { Write-Host '  No TopLeaf setup is carried: the TopLeaf option does not exist in this Setup.' }
