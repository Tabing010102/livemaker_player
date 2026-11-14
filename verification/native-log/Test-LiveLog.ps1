param([Parameter(Mandatory)][string]$Output,[string]$Compiler='C:\Program Files (x86)\Dev-Cpp\MinGW32\bin\gcc.exe')
$ErrorActionPreference='Stop'
$Output=[IO.Path]::GetFullPath($Output)
if((Test-Path $Output) -and (Get-ChildItem $Output -Force)){throw 'Output must be empty.'}
New-Item -ItemType Directory -Force $Output|Out-Null
& "$PSScriptRoot/Build-LiveLog.ps1" -Output "$Output/LiveLog.dll" -Compiler $Compiler|Out-Host
& $Compiler -m32 -O2 -Wall -Wextra -Werror -static-libgcc -o "$Output/Harness.exe" "$PSScriptRoot/Harness.c" "$PSScriptRoot/AbiCall.S"
if($LASTEXITCODE){throw 'Harness compilation failed.'}
$results=@()
foreach($mode in 'default','line','periodic'){
    foreach($kind in 'normal','abrupt','hang','bad-path'){
        $directory=Join-Path $Output "$mode-$kind";New-Item -ItemType Directory $directory|Out-Null
        Copy-Item "$Output/LiveLog.dll","$Output/Harness.exe" $directory
        $start=[Diagnostics.ProcessStartInfo]::new("$directory/Harness.exe")
        $start.UseShellExecute=$false;$start.WorkingDirectory=$directory;$start.RedirectStandardOutput=$true
        $start.Environment.Remove('LM_LIVELOG_FLUSH')|Out-Null
        if($mode -ne 'default'){$start.Environment['LM_LIVELOG_FLUSH']=$mode}
        $start.ArgumentList.Add($kind)
        if($kind -eq 'bad-path'){$start.ArgumentList.Add('missing-parent/requested.txt')}
        $process=[Diagnostics.Process]::Start($start)
        $report=$process.StandardOutput.ReadLine()
        if($report -ne 'abiErrors=0 pointerBits=32'){throw $report}
        if($kind -eq 'hang'){
            # Read before killing: even the unflushed periodic tail must already be visible outside the process.
            if(!(Get-Content "$directory/probe-livelog.txt" -Raw).Contains('LAST-LINE-BEFORE-EXIT')){throw 'Missing live tail'}
            $process.Kill()
        }
        if(!$process.WaitForExit(5000)){$process.Kill();throw 'Harness timeout'}
        $expected=if($kind -eq 'abrupt'){77}elseif($kind -eq 'hang'){-1}else{0}
        if($process.ExitCode -ne $expected){throw "Unexpected harness exit $($process.ExitCode)"}
        $fixed=[IO.File]::ReadAllBytes("$directory/probe-livelog.txt")
        if($kind -ne 'bad-path' -and [Convert]::ToHexString($fixed) -ne [Convert]::ToHexString([IO.File]::ReadAllBytes("$directory/requested.txt"))){throw 'Dual logs differ'}
        if(![Text.Encoding]::ASCII.GetString($fixed).Contains('LAST-LINE-BEFORE-EXIT')){throw 'Missing persisted tail'}
        if($mode -eq 'default' -and ![Text.Encoding]::ASCII.GetString($fixed).Contains('flush=64-lines-or-250ms')){throw 'Wrong default flush policy'}
        $results+=@{policy=$mode;mode=$kind;exitCode=$process.ExitCode;abiErrors=0;bytes=$fixed.Length};$process.Dispose()
    }
}
$results|ConvertTo-Json|Set-Content "$Output/results.json" -Encoding utf8
Write-Output '12 exact-ABI / process-termination checks passed.'
