# Windows PowerShell's built-in WinRT projection; no network or clipboard access.
# Delphi TMessageForm paints its TLabel directly, so it has no child HWND for WM_GETTEXT.
param([Parameter(Mandatory)][string]$Image,[Parameter(Mandatory)][int]$Top,[Parameter(Mandatory)][int]$Bottom,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime,System.Drawing
$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
$null=[Windows.Globalization.Language,Windows.Globalization,ContentType=WindowsRuntime]
$asTask=[System.WindowsRuntimeSystemExtensions].GetMethods()|Where-Object {$_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'}|Select-Object -First 1
function Await($Operation,[type]$Type){$task=$asTask.MakeGenericMethod($Type).Invoke($null,@($Operation));$task.GetAwaiter().GetResult()}
$engine=[Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('ja'))
if(!$engine){throw 'Japanese OCR language is unavailable'}
$bitmap=[Drawing.Bitmap]::new($Image)
$top=[Math]::Max(0,[Math]::Min($Top,$bitmap.Height-1))
$height=[Math]::Min($bitmap.Height,$Bottom)-$top
if($height -le 0){$bitmap.Dispose();throw 'Empty dialog body'}
# Ignore the coloured warning/information icon at the left of VCL message labels.
$left=0;for($x=0;$x -lt [Math]::Min($bitmap.Width/4,54);$x++){for($y=$top;$y -lt $top+$height;$y++){$c=$bitmap.GetPixel($x,$y);if([Math]::Abs([int]$c.R-$c.B) -gt 100){$left=$x+3;break}}}
$width=$bitmap.Width-$left
$scale=[Math]::Min(3,[Math]::Max(1,[int][Math]::Floor([Windows.Media.Ocr.OcrEngine]::MaxImageDimension/[Math]::Max($width,$height))))
$scaled=[Drawing.Bitmap]::new(($width*$scale),($height*$scale));$g=[Drawing.Graphics]::FromImage($scaled);$stream=[IO.MemoryStream]::new()
try{
    $g.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic;$g.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.DrawImage($bitmap,[Drawing.Rectangle]::new(0,0,$scaled.Width,$scaled.Height),[Drawing.Rectangle]::new($left,$top,$width,$height),[Drawing.GraphicsUnit]::Pixel)
    $scaled.Save($stream,[Drawing.Imaging.ImageFormat]::Png);$stream.Position=0
    $inputStream=[System.IO.WindowsRuntimeStreamExtensions]::AsRandomAccessStream($stream)
    $decoder=Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($inputStream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $pixels=Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap,Windows.Graphics.Imaging,ContentType=WindowsRuntime])
    $result=Await ($engine.RecognizeAsync($pixels)) ([Windows.Media.Ocr.OcrResult,Windows.Foundation,ContentType=WindowsRuntime])
    [IO.File]::WriteAllText($Output,(@($result.Lines|ForEach-Object {($_.Words|ForEach-Object Text) -join ''}) -join "`n"),[Text.UTF8Encoding]::new($false))
}finally{$g.Dispose();$scaled.Dispose();$bitmap.Dispose();$stream.Dispose()}
