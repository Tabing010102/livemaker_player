# Offline checks. Supply a copy destination; never write beside the original capture.
param([Parameter(Mandatory)][string]$Output,[string]$InteropPng)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/NativeLog.ps1"
New-Item -ItemType Directory -Force $Output|Out-Null
$dialog=@{Class='TMessageForm';Handle=17;Text='本文';Buttons=@(@{Id=1;Text='OK'});BodyTop=25;BodyBottom=95}
$static=Get-NativeDialogBody $dialog '' '';if($static.text -cne '本文' -or $static.source -ne 'static-control'){throw 'Static body selection failed'}
$dialog.Text='';$exact="このセーブデータは使用できません`r`n終了します"
[IO.File]::WriteAllText("$Output/probe-dialog-17.txt",$exact)
$paint=Get-NativeDialogBody $dialog '' $Output;if($paint.text -cne $exact -or $paint.source -ne 'painted-label'){throw 'Painted-label selection failed'}
$missing=Get-NativeDialogBody $dialog '' '';if($missing.text -or $missing.source -ne 'unavailable'){throw 'Button mistaken for body'}
$ocr=$null
if($InteropPng){
    $png=Join-Path $Output 'interop.png';Copy-Item -LiteralPath $InteropPng -Destination $png
    $ocr=Get-NativeDialogBody $dialog $png ''
    if($ocr.source -ne 'screenshot-ocr-ja' -or !$ocr.text.Contains('使用できません') -or !$ocr.text.Contains('終了します') -or $ocr.text.Contains('OK')){throw "Body-band OCR regression: $($ocr.text)"}
}
@{static=$static;paintedFixture=$paint;unavailable=$missing;archivedScreenshot=$ocr;buttons=$dialog.Buttons}|ConvertTo-Json -Depth 6|Set-Content "$Output/dialog-check.json" -Encoding utf8
