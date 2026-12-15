# make_ico.ps1 —— 把一张 PNG 转成多尺寸 ICO（BMP/DIB 条目，兼容 csc /win32icon 与资源管理器）
param(
  [string]$InPng,
  [string]$OutIco,
  [int[]]$Sizes = @(16,24,32,48,64,128,256)
)

Add-Type -AssemblyName System.Drawing

$src = [System.Drawing.Image]::FromFile($InPng)
$entries = @()

foreach ($s in $Sizes) {
  $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)
  $g.DrawImage($src, 0, 0, $s, $s)
  $g.Dispose()

  # 256 用 PNG 编码（Vista+ 标准做法，资源管理器“大图标/特大图标”就认这一档）；
  # 小于 256 用 DIB，兼容老 API 与 csc。
  if ($s -ge 256) {
    $msPng = New-Object System.IO.MemoryStream
    $bmp.Save($msPng, [System.Drawing.Imaging.ImageFormat]::Png)
    $entries += [pscustomobject]@{ Size = $s; Bytes = $msPng.ToArray(); IsPng = $true }
    $msPng.Dispose()
    $bmp.Dispose()
    continue
  }

  # 取像素（32bpp ARGB）
  $rect = New-Object System.Drawing.Rectangle(0, 0, $s, $s)
  $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $stride = $data.Stride
  $buf = New-Object byte[] ($stride * $s)
  [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $buf, 0, $buf.Length)
  $bmp.UnlockBits($data)
  $bmp.Dispose()

  $ms = New-Object System.IO.MemoryStream
  $bw = New-Object System.IO.BinaryWriter($ms)

  # BITMAPINFOHEADER（高度写两倍，含 AND 掩码）
  $bw.Write([UInt32]40)
  $bw.Write([Int32]$s)
  $bw.Write([Int32]($s * 2))
  $bw.Write([UInt16]1)
  $bw.Write([UInt16]32)
  $bw.Write([UInt32]0)          # BI_RGB
  $bw.Write([UInt32]($s * $s * 4))
  $bw.Write([Int32]0); $bw.Write([Int32]0)
  $bw.Write([UInt32]0); $bw.Write([UInt32]0)

  # XOR：BGRA 自下而上
  for ($y = $s - 1; $y -ge 0; $y--) {
    for ($x = 0; $x -lt $s; $x++) {
      $o = $y * $stride + $x * 4
      $bw.Write($buf[$o + 0])   # B
      $bw.Write($buf[$o + 1])   # G
      $bw.Write($buf[$o + 2])   # R
      $bw.Write($buf[$o + 3])   # A
    }
  }

  # AND 掩码：每行按 4 字节对齐，全 0（交给 alpha 通道）
  $rowBytes = [Math]::Ceiling($s / 32.0) * 4
  $and = New-Object byte[] ($rowBytes * $s)
  $bw.Write($and)
  $bw.Flush()

  $entries += [pscustomobject]@{ Size = $s; Bytes = $ms.ToArray() }
  $ms.Dispose()
}
$src.Dispose()

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($out)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
  $dim = if ($e.Size -ge 256) { 0 } else { $e.Size }
  $w.Write([byte]$dim); $w.Write([byte]$dim)
  $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([UInt16]1); $w.Write([UInt16]32)
  $w.Write([UInt32]$e.Bytes.Length)
  $w.Write([UInt32]$offset)
  $offset += $e.Bytes.Length
}
foreach ($e in $entries) { $w.Write($e.Bytes) }
$w.Flush()
[System.IO.File]::WriteAllBytes($OutIco, $out.ToArray())
$w.Dispose(); $out.Dispose()
"sizes: " + (($entries | ForEach-Object { $_.Size }) -join ",") + "  -> $OutIco"
