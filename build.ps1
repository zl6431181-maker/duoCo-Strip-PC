param(
    [string]$OutName = 'duoCoStrip.exe'
)
$ErrorActionPreference = 'Stop'
$root = 'C:\Users\zl643\.gemini\antigravity\scratch\duoCo_Strip_PC'
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = "$fw\csc.exe"

# 1. Generate app.ico
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(64, 64)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)
$bg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(20, 24, 38))
$g.FillEllipse($bg, 2, 2, 60, 60)
$cols = @(
    [System.Drawing.Color]::FromArgb(255, 64, 96),
    [System.Drawing.Color]::FromArgb(255, 180, 40),
    [System.Drawing.Color]::FromArgb(64, 235, 140),
    [System.Drawing.Color]::FromArgb(40, 210, 255),
    [System.Drawing.Color]::FromArgb(145, 90, 255),
    [System.Drawing.Color]::FromArgb(255, 70, 210)
)
for ($i = 0; $i -lt $cols.Length; $i++) {
    $pen = New-Object System.Drawing.Pen($cols[$i], 8)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($pen, 10, 10, 44, 44, ($i * 60 - 85), 46)
    $pen.Dispose()
}
$centerBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
$g.FillEllipse($centerBrush, 24, 24, 16, 16)
$centerBrush.Dispose()
$bg.Dispose()
$g.Dispose()

$icoPath = "$root\assets\app.ico"
$msPng = New-Object System.IO.MemoryStream
$bmp.Save($msPng, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $msPng.ToArray()
$msPng.Dispose()
$bmp.Dispose()

# Write standard PNG-wrapped ICO (Vista+ compatible)
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)   # reserved
$bw.Write([uint16]1)   # type = ICO
$bw.Write([uint16]1)   # image count
$bw.Write([byte]64)    # width
$bw.Write([byte]64)    # height
$bw.Write([byte]0)     # palette
$bw.Write([byte]0)     # reserved
$bw.Write([uint16]1)   # planes
$bw.Write([uint16]32)  # bpp
$bw.Write([uint32]$pngBytes.Length)
$bw.Write([uint32]22)  # offset
$bw.Write($pngBytes)
$bw.Flush()
$bw.Dispose()
$fs.Dispose()

# 2. Build resource flags for embedded MP3s and default wallpaper
$resArgs = @()
Get-ChildItem "$root\assets\musics\*.mp3" | ForEach-Object {
    $resArgs += "/resource:$($_.FullName),musics.$($_.Name)"
}
if (Test-Path "$root\assets\default_wallpaper.jpg") {
    $resArgs += "/resource:$root\assets\default_wallpaper.jpg,wallpaper.default_wallpaper.jpg"
}
if (Test-Path "$root\assets\intro.mp4") {
    $resArgs += "/resource:$root\assets\intro.mp4,media.intro.mp4"
}

# 3. Compile WPF + WinRT BLE executable
$outExe = "$root\dist\$OutName"
$srcFiles = Get-ChildItem "$root\src\*.cs" | ForEach-Object { $_.FullName }

$args = @(
    '/nologo',
    '/optimize+',
    '/target:winexe',
    "/win32icon:$icoPath",
    "/out:$outExe",
    "/r:$fw\WPF\PresentationFramework.dll",
    "/r:$fw\WPF\PresentationCore.dll",
    "/r:$fw\WPF\WindowsBase.dll",
    "/r:$fw\System.Xaml.dll",
    "/r:$fw\System.Drawing.dll",
    "/r:$fw\System.Windows.Forms.dll",
    "/r:$fw\System.Runtime.Serialization.dll",
    "/r:$fw\System.Runtime.dll",
    "/r:$fw\System.Threading.Tasks.dll",
    "/r:$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
    '/r:C:\Windows\System32\WinMetadata\Windows.Foundation.winmd',
    '/r:C:\Windows\System32\WinMetadata\Windows.Devices.winmd',
    '/r:C:\Windows\System32\WinMetadata\Windows.Storage.winmd'
) + $resArgs + $srcFiles

& $csc @args
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

Get-Item $outExe | Select-Object FullName, Length, LastWriteTime
