# Builds Forest Focus with the C# compiler that ships with Windows (.NET Framework 4.8).
# No SDK, NuGet restore or admin rights are needed.
#   -TestsOnly      build (and with -RunTests run) only the unit tests
#   -OutDir PATH    put the app somewhere other than .\dist (dist cannot be rebuilt while the app runs from it)
param([switch]$TestsOnly, [switch]$RunTests, [switch]$Audio, [string]$OutDir)
$ErrorActionPreference = 'Stop'
try { (Get-Process -Id $PID).PriorityClass = 'BelowNormal' } catch { }   # the compiler and the tests inherit this: a build never takes frames from a game in front
$root = $PSScriptRoot
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'
$dist = if ($OutDir) { $OutDir } else { Join-Path $root 'dist' }
$obj  = Join-Path $root 'obj'
New-Item -ItemType Directory -Force $dist, $obj | Out-Null
$dist = (Resolve-Path $dist).Path

$core = @(Get-ChildItem (Join-Path $root 'src\Core') -Filter *.cs) + @(Get-ChildItem (Join-Path $root 'src\Audio') -Filter *.cs) | ForEach-Object FullName
$refs = @('System.dll','System.Core.dll','System.Runtime.Serialization.dll','System.Xml.dll')

function Invoke-Csc([string[]]$cscArgs) {
    & $csc @cscArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
}

# ---- tests
$testExe = Join-Path $obj 'ForestFocus.Tests.exe'
$a = @('/nologo','/target:exe','/optimize+','/warn:4','/codepage:65001',"/out:$testExe") + ($refs | ForEach-Object { "/r:$_" }) + $core + @(Get-ChildItem (Join-Path $root 'tests') -Filter *.cs | ForEach-Object FullName)
# Grab: the tests also let Windows read a sentence they draw (src\App\GrabOcr.cs, Windows' own text recognition)
$a += @('/r:System.Drawing.dll', "/r:$(Join-Path $env:WINDIR 'System32\WinMetadata\Windows.Foundation.winmd')", "/r:$(Join-Path $env:WINDIR 'System32\WinMetadata\Windows.Media.winmd')", "/r:$(Join-Path $env:WINDIR 'System32\WinMetadata\Windows.Graphics.winmd')", "/r:$(Join-Path $env:WINDIR 'System32\WinMetadata\Windows.Storage.winmd')", "/r:$(Join-Path $fw 'System.Runtime.dll')", "/r:$(Join-Path $fw 'System.Runtime.InteropServices.WindowsRuntime.dll')", (Join-Path $root 'src\App\GrabOcr.cs'))
Invoke-Csc $a
Write-Host "Built $testExe"
if ($RunTests) {
    $targs = @(); if ($Audio) { $targs += '--audio' }
    & $testExe @targs
    if ($LASTEXITCODE -ne 0) { throw 'tests failed' }
}
if ($TestsOnly) { return }

# ---- icon
$ico = Join-Path $obj 'ForestFocus.ico'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\make-icon.ps1') -Out $ico
if (-not (Test-Path $ico)) { throw 'icon generation failed' }

# ---- app
# Windows' own "now playing" interface (winmd) and the two small bridge libraries the compiler needs to read it.
$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
$winrt = @((Join-Path $winmd 'Windows.Foundation.winmd'), (Join-Path $winmd 'Windows.Media.winmd'), (Join-Path $winmd 'Windows.Storage.winmd'), (Join-Path $winmd 'Windows.Devices.winmd'), (Join-Path $winmd 'Windows.Graphics.winmd'),
           (Join-Path $fw 'System.Runtime.dll'), (Join-Path $fw 'System.Runtime.InteropServices.WindowsRuntime.dll'))
# Microsoft's WebView2 (the Claude tab). The three files in lib\webview2 are from Microsoft's own package
# "Microsoft.Web.WebView2" (lib\net462 + runtimes\win-x64\native), all signed by Microsoft; they travel beside the exe.
$wv2 = Join-Path $root 'lib\webview2'
$wv2Files = @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll')
foreach ($f in $wv2Files) {
    $sig = Get-AuthenticodeSignature (Join-Path $wv2 $f)
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { throw "$f is not a validly signed Microsoft file" }
}

$app = @(Get-ChildItem (Join-Path $root 'src\App') -Filter *.cs | ForEach-Object FullName)
$exe = Join-Path $dist 'ForestFocus.exe'
$a = @('/nologo','/target:winexe','/optimize+','/warn:4','/platform:anycpu','/codepage:65001',"/out:$exe",
       "/win32manifest:$(Join-Path $root 'src\App\app.manifest')", "/win32icon:$ico",
       "/resource:$(Join-Path $root 'src\App\Styles.xaml'),ForestFocus.Styles.xaml",
       "/r:$wpf\PresentationCore.dll", "/r:$wpf\PresentationFramework.dll", "/r:$wpf\WindowsBase.dll",
       '/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.IO.Compression.dll','/r:System.Security.dll',
       "/r:$(Join-Path $wv2 'Microsoft.Web.WebView2.Core.dll')", "/r:$(Join-Path $wv2 'Microsoft.Web.WebView2.Wpf.dll')") +
     ($winrt | ForEach-Object { "/r:$_" }) + ($refs | ForEach-Object { "/r:$_" }) + $core + $app
Invoke-Csc $a
Copy-Item (Join-Path $root 'src\App\App.config') (Join-Path $dist 'ForestFocus.exe.config') -Force
foreach ($f in $wv2Files) { Copy-Item (Join-Path $wv2 $f) (Join-Path $dist $f) -Force }
Write-Host "Built $exe"
