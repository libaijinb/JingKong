<#
.SYNOPSIS
    零依赖 3 秒一键编译 JingKong（净空）独立 64 位原生 WPF 可执行文件。
    无需安装 Visual Studio 或 .NET SDK，直接调用 Windows 自带的 .NET Framework 4.x csc.exe。
#>
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$distDir = Join-Path $root 'dist'
$assetsDir = Join-Path $root 'assets'
New-Item -ItemType Directory -Force -Path $distDir, $assetsDir | Out-Null

$icoPath = Join-Path $assetsDir 'app.ico'
$exePath = Join-Path $distDir 'JingKong-v2.0.0-win64.exe'

Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(64, 64, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, 0)),
    (New-Object System.Drawing.Point(64, 64)),
    [System.Drawing.Color]::FromArgb(255, 24, 30, 42),
    [System.Drawing.Color]::FromArgb(255, 16, 20, 28)
)
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$r = 16
$path.AddArc(4, 4, $r*2, $r*2, 180, 90)
$path.AddArc(60 - $r*2, 4, $r*2, $r*2, 270, 90)
$path.AddArc(60 - $r*2, 60 - $r*2, $r*2, $r*2, 0, 90)
$path.AddArc(4, 60 - $r*2, $r*2, $r*2, 90, 90)
$path.CloseFigure()
$g.FillPath($bgBrush, $path)

$borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 47, 111, 235), 2.0)
$g.DrawPath($borderPen, $path)

$b1 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 59, 130, 246))
$b2 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 63, 185, 132))
$g.FillRectangle($b1, 16, 22, 20, 7)
$g.FillRectangle($b2, 39, 22, 9, 7)
$g.FillRectangle($b1, 16, 35, 12, 7)
$g.FillRectangle($b2, 31, 35, 17, 7)
$g.Dispose()

$msPng = New-Object System.IO.MemoryStream
$bmp.Save($msPng, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $msPng.ToArray()
$bmp.Dispose()

$fsIco = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fsIco)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]1)
$bw.Write([byte]64); $bw.Write([byte]64); $bw.Write([byte]0); $bw.Write([byte]0)
$bw.Write([uint16]1); $bw.Write([uint16]32)
$bw.Write([uint32]$pngBytes.Length); $bw.Write([uint32]22)
$bw.Write($pngBytes)
$bw.Close(); $fsIco.Close()

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$csFile = Join-Path $root 'src\JingKong.cs'
$manifestFile = Join-Path $root 'src\app.manifest'

$utf8Bom = New-Object System.Text.UTF8Encoding($true)
[System.IO.File]::WriteAllText($csFile, [System.IO.File]::ReadAllText($csFile, [System.Text.Encoding]::UTF8), $utf8Bom)

& $csc /nologo /platform:x64 /target:winexe /optimize+ `
    "/out:$exePath" `
    "/win32icon:$icoPath" `
    "/win32manifest:$manifestFile" `
    "/r:$wpfDir\PresentationCore.dll" `
    "/r:$wpfDir\PresentationFramework.dll" `
    "/r:$wpfDir\WindowsBase.dll" `
    "/r:System.Xaml.dll" `
    "/r:System.ServiceProcess.dll" `
    $csFile

if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $LASTEXITCODE" }
$sizeKB = [math]::Round((Get-Item $exePath).Length / 1KB, 1)
Write-Host "Build succeeded: $exePath ($sizeKB KB)" -ForegroundColor Green
