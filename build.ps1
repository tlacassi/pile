$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
Add-Type -AssemblyName System.Drawing

# Icône : une petite pile de feuilles avec une flèche vers le bas.
if (-not (Test-Path pile.ico)) {
    $bmp = New-Object System.Drawing.Bitmap 256, 256
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(150, 190, 255))), 56, 16, 144, 40)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(90, 150, 245))), 36, 48, 184, 40)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(35, 105, 220))), 16, 80, 224, 160)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 22
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.DrawLine($pen, 128, 110, 128, 200)
    $g.DrawLines($pen, [System.Drawing.Point[]]@((New-Object System.Drawing.Point 88, 164), (New-Object System.Drawing.Point 128, 204), (New-Object System.Drawing.Point 168, 164)))
    $png = New-Object System.IO.MemoryStream
    $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $png.ToArray()
    $out = New-Object System.IO.BinaryWriter ([System.IO.File]::Create("$PSScriptRoot\pile.ico"))
    $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]1)
    $out.Write([byte]0); $out.Write([byte]0); $out.Write([byte]0); $out.Write([byte]0)
    $out.Write([uint16]1); $out.Write([uint16]32); $out.Write([uint32]$bytes.Length); $out.Write([uint32]22)
    $out.Write($bytes); $out.Close()
}

& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    /win32icon:pile.ico /out:Pile.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll Pile.cs Theme.cs Panel.cs
if ($LASTEXITCODE -ne 0) { throw "La compilation a échoué" }
