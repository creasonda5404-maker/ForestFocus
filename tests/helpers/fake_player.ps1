# A silent, real Windows media session (title/artist/cover/timeline) for testing the Music tab and the mixer.
# No sound is produced: the file it plays is silence and the player's own volume is zero.
#   powershell -File fake_player.ps1 -Seconds 60 -StartAt 100 -Title "Bohemian Rhapsody" -Artist Queen -Album "A Night at the Opera"
param([int]$Seconds = 40, [double]$StartAt = 0, [string]$Title = 'Midnight Canopy', [string]$Artist = 'The Test Sprouts', [string]$Album = 'Forest Sessions')
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path

# the silent sound file is made on first use (8 kHz, 8 bit, mono, about six minutes of nothing) and kept in obj
$obj = Join-Path (Split-Path -Parent (Split-Path -Parent $dir)) 'obj'
New-Item -ItemType Directory -Force $obj | Out-Null
$wav = Join-Path $obj 'silent.wav'
if (-not (Test-Path $wav)) {
    $rate = 8000; $secs = 354
    $block = New-Object byte[] $rate
    for ($i = 0; $i -lt $rate; $i++) { $block[$i] = 128 }
    $fs = [IO.File]::Create($wav); $bw = New-Object IO.BinaryWriter $fs
    $ascii = [Text.Encoding]::ASCII
    $bw.Write($ascii.GetBytes('RIFF')); $bw.Write([int](36 + $rate * $secs)); $bw.Write($ascii.GetBytes('WAVEfmt '))
    $bw.Write([int]16); $bw.Write([int16]1); $bw.Write([int16]1); $bw.Write([int]$rate); $bw.Write([int]$rate); $bw.Write([int16]1); $bw.Write([int16]8)
    $bw.Write($ascii.GetBytes('data')); $bw.Write([int]($rate * $secs))
    for ($i = 0; $i -lt $secs; $i++) { $bw.Write($block) }
    $bw.Dispose(); $fs.Dispose()
}

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.Playback.MediaPlayer, Windows.Media.Playback, ContentType = WindowsRuntime]
$null = [Windows.Media.Core.MediaSource, Windows.Media.Core, ContentType = WindowsRuntime]
$null = [Windows.Media.Playback.MediaPlaybackItem, Windows.Media.Playback, ContentType = WindowsRuntime]
$null = [Windows.Storage.Streams.RandomAccessStreamReference, Windows.Storage.Streams, ContentType = WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($op, $type) { $t = $asTask.MakeGenericMethod($type).Invoke($null, @($op)); $t.Wait(-1) | Out-Null; $t.Result }
$src = [Windows.Media.Core.MediaSource]::CreateFromUri([Uri]("file:///" + $wav.Replace([string][char]92, '/')))
$item = New-Object Windows.Media.Playback.MediaPlaybackItem $src
$p = $item.GetDisplayProperties()
$p.Type = [Windows.Media.MediaPlaybackType]::Music
$p.MusicProperties.Title = $Title; $p.MusicProperties.Artist = $Artist; $p.MusicProperties.AlbumTitle = $Album
try {
    # the cover has to come from a real file object: a file:// address is not honoured for thumbnails
    $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync((Join-Path $dir 'cover.png'))) ([Windows.Storage.StorageFile])
    $p.Thumbnail = [Windows.Storage.Streams.RandomAccessStreamReference]::CreateFromFile($file)
    "cover attached"
} catch { "cover failed: $_" }
$item.ApplyDisplayProperties($p)
$mp = New-Object Windows.Media.Playback.MediaPlayer
$mp.Volume = 0; $mp.IsMuted = $true
$mp.Source = $item
$mp.Play()
Start-Sleep -Milliseconds 900
if ($StartAt -gt 0) { $mp.PlaybackSession.Position = [TimeSpan]::FromSeconds($StartAt) }
"fake player running for $Seconds s"
Start-Sleep -Seconds $Seconds
$mp.Pause(); $mp.Dispose()
