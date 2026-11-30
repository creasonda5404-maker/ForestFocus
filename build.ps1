# Builds Forest Focus with the C# compiler that ships with Windows (.NET Framework 4.8).
# No SDK, NuGet packages, downloads or admin rights are needed.
param([switch]$TestsOnly, [switch]$RunTests, [switch]$Audio)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'
$dist = Join-Path $root 'dist'
$obj  = Join-Path $root 'obj'
New-Item -ItemType Directory -Force $dist, $obj | Out-Null

$core = @(Get-ChildItem (Join-Path $root 'src\Core') -Filter *.cs) + @(Get-ChildItem (Join-Path $root 'src\Audio') -Filter *.cs) | ForEach-Object FullName
$refs = @('System.dll','System.Core.dll','System.Runtime.Serialization.dll','System.Xml.dll')

function Invoke-Csc([string[]]$cscArgs) {
    & $csc @cscArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
}

# ---- tests
$testExe = Join-Path $obj 'ForestFocus.Tests.exe'
$a = @('/nologo','/target:exe','/optimize+','/warn:4',"/out:$testExe") + ($refs | ForEach-Object { "/r:$_" }) + $core + (Join-Path $root 'tests\Tests.cs')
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
$app = @(Get-ChildItem (Join-Path $root 'src\App') -Filter *.cs | ForEach-Object FullName)
$exe = Join-Path $dist 'ForestFocus.exe'
$a = @('/nologo','/target:winexe','/optimize+','/warn:4','/platform:anycpu',"/out:$exe",
       "/win32manifest:$(Join-Path $root 'src\App\app.manifest')", "/win32icon:$ico",
       "/resource:$(Join-Path $root 'src\App\Styles.xaml'),ForestFocus.Styles.xaml",
       "/r:$wpf\PresentationCore.dll", "/r:$wpf\PresentationFramework.dll", "/r:$wpf\WindowsBase.dll",
       '/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll') + ($refs | ForEach-Object { "/r:$_" }) + $core + $app
Invoke-Csc $a
Copy-Item (Join-Path $root 'src\App\App.config') (Join-Path $dist 'ForestFocus.exe.config') -Force
Write-Host "Built $exe"
