param(
    [Parameter(Mandatory)][string]$Output,
    [string]$Compiler='C:\Program Files (x86)\Dev-Cpp\MinGW32\bin\gcc.exe'
)
$ErrorActionPreference='Stop'
$Output=[IO.Path]::GetFullPath($Output)
if(!(Test-Path $Compiler)){throw "32-bit MinGW GCC not found: $Compiler (use -Compiler)."}
New-Item -ItemType Directory -Force ([IO.Path]::GetDirectoryName($Output))|Out-Null
& $Compiler -m32 -O2 -Wall -Wextra -Werror -shared -static-libgcc -o $Output "$PSScriptRoot/LiveLog.c" -lgdi32
if($LASTEXITCODE){throw 'LiveLog compilation failed.'}
$bytes=[IO.File]::ReadAllBytes($Output);$pe=[BitConverter]::ToInt32($bytes,0x3c)
if([BitConverter]::ToUInt16($bytes,$pe+4) -ne 0x14c){throw 'LiveLog must be an I386 PE DLL.'}
@{schema=1;machine='I386';sourceSha256=(Get-FileHash "$PSScriptRoot/LiveLog.c").Hash;dllSha256=(Get-FileHash $Output).Hash;
    compiler=(& $Compiler --version | Select-Object -First 1);abi='EAX PChar; Final no args; void return; no stack args';
    exports=@('LiveLogInit','LiveLogWrite','LiveLogFinal')} | ConvertTo-Json | Set-Content "$Output.build.json" -Encoding utf8
Write-Output $Output
