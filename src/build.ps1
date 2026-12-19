$ErrorActionPreference = "Stop"
$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$hubRoot = Split-Path -Parent $srcDir
$icoPath = Join-Path $srcDir "app.ico"
$outExe = Join-Path $hubRoot "ArabicGamesHub.exe"

# Generate crisp 64x64 rounded gold & obsidian Arabic shield icon (.ico with PNG payload)
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(64, 64)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)
$bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 16, 21, 29))
$goldBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 227, 179, 65))
$pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 227, 179, 65), 3.0)
$g.FillEllipse($bgBrush, 3, 3, 58, 58)
$g.DrawEllipse($pen, 3, 3, 58, 58)
$font = New-Object System.Drawing.Font("Tahoma", 28, [System.Drawing.FontStyle]::Bold)
$sf = New-Object System.Drawing.StringFormat
$sf.Alignment = [System.Drawing.StringAlignment]::Center
$sf.LineAlignment = [System.Drawing.StringAlignment]::Center
$g.DrawString("ع", $font, $goldBrush, (New-Object System.Drawing.RectangleF(0, 2, 64, 60)), $sf)
$g.Dispose()
$msPng = New-Object System.IO.MemoryStream
$bmp.Save($msPng, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $msPng.ToArray()
$bmp.Dispose()
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]1) # ICONDIR
$bw.Write([Byte]64); $bw.Write([Byte]64); $bw.Write([Byte]0); $bw.Write([Byte]0)
$bw.Write([UInt16]1); $bw.Write([UInt16]32)
$bw.Write([UInt32]$pngBytes.Length); $bw.Write([UInt32]22)
$bw.Write($pngBytes)
$bw.Close(); $fs.Close()

$fx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fx "csc.exe"
$wpf = Join-Path $fx "WPF"

$args = @(
    "/nologo",
    "/codepage:65001",
    "/target:winexe",
    "/optimize+",
    "/platform:anycpu",
    "/win32icon:$icoPath",
    "/out:$outExe",
    "/r:$fx\System.dll",
    "/r:$fx\System.Core.dll",
    "/r:$fx\System.Xaml.dll",
    "/r:$fx\System.Web.Extensions.dll",
    "/r:$fx\System.IO.Compression.dll",
    "/r:$fx\System.IO.Compression.FileSystem.dll",
    "/r:$fx\System.Windows.Forms.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$wpf\PresentationCore.dll",
    "/r:$wpf\PresentationFramework.dll",
    (Join-Path $srcDir "MainApp.cs")
)
& $csc @args
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE" }
Write-Host "Built successfully -> $outExe ($((Get-Item $outExe).Length) B)"
