# Shared preparation helpers. This file is dot-sourced by the suite and its regression checks.

function ConvertTo-ScenarioCanonicalValue($Value) {
    if ($Value -is [Collections.IDictionary]) {
        $ordered = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
        $keys = [string[]]@($Value.Keys)
        [Array]::Sort($keys, [StringComparer]::Ordinal)
        foreach ($key in $keys) { $ordered.Add($key, (ConvertTo-ScenarioCanonicalValue $Value[$key])) }
        return ,$ordered
    }
    if ($Value -is [Collections.IEnumerable] -and $Value -isnot [string]) {
        $items = [Collections.Generic.List[object]]::new()
        foreach ($item in $Value) { $items.Add((ConvertTo-ScenarioCanonicalValue $item)) }
        return ,$items.ToArray()
    }
    return $Value
}

function Get-ScenarioObjectHash($Value) {
    $json = ConvertTo-Json -InputObject (ConvertTo-ScenarioCanonicalValue $Value) -Depth 100 -Compress
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($json))).ToLowerInvariant()
}

function Get-ScenarioTreeManifest([string] $Directory) {
    $root = [IO.Path]::GetFullPath($Directory)
    $options = [IO.EnumerationOptions]::new()
    $options.RecurseSubdirectories = $true
    $options.AttributesToSkip = [IO.FileAttributes]::ReparsePoint
    $options.IgnoreInaccessible = $false
    $paths = [IO.Directory]::GetFiles($root, '*', $options)
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    foreach ($path in $paths) {
        [ordered]@{ Path = [IO.Path]::GetRelativePath($root, $path).Replace('\', '/'); Hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
    }
}

function Resolve-ScenarioCli([string] $Cli, [string] $DebugCli, [string] $ReleaseCli) {
    if ($Cli) {
        if (!(Test-Path -LiteralPath $Cli -PathType Leaf)) { throw "Missing CLI: $Cli" }
        return [IO.Path]::GetFullPath($Cli)
    }
    if (Test-Path -LiteralPath $ReleaseCli -PathType Leaf) {
        $current = $true
        if (Test-Path -LiteralPath $DebugCli -PathType Leaf) {
            $debugRoot = Split-Path $DebugCli
            $releaseRoot = Split-Path $ReleaseCli
            # Compare compiled outputs, including Core/Media DLLs, not just the apphost EXE.
            # Incremental builds leave configuration-specific runtimeconfig JSON older than the assemblies.
            foreach ($file in Get-ChildItem -LiteralPath $debugRoot -File -Recurse -Force | Where-Object { $_.Extension -in @('.exe', '.dll') }) {
                $peer = Join-Path $releaseRoot ([IO.Path]::GetRelativePath($debugRoot, $file.FullName))
                if (!(Test-Path -LiteralPath $peer -PathType Leaf) -or (Get-Item -LiteralPath $peer).LastWriteTimeUtc -lt $file.LastWriteTimeUtc) {
                    $current = $false
                    break
                }
            }
            foreach ($name in 'lmplayer.deps.json', 'lmplayer.runtimeconfig.json') {
                if ((Test-Path -LiteralPath (Join-Path $debugRoot $name)) -and !(Test-Path -LiteralPath (Join-Path $releaseRoot $name))) { $current = $false }
            }
        }
        if ($current) { return [IO.Path]::GetFullPath($ReleaseCli) }
    }
    if (!(Test-Path -LiteralPath $DebugCli -PathType Leaf)) { throw 'Build the CLI in Debug or Release, or specify -Cli.' }
    return [IO.Path]::GetFullPath($DebugCli)
}

function Get-ScenarioDefaultCacheDirectory([string] $Repository) {
    $common = & git -C $Repository rev-parse --git-common-dir
    if ($LASTEXITCODE) { throw 'Cannot locate the workspace cache; specify -CacheDirectory.' }
    $gitDirectory = [IO.Path]::GetFullPath($common.Trim(), $Repository)
    $workspace = Split-Path (Split-Path $gitDirectory)
    return Join-Path $workspace 'tmp/p6-play/scenario-cache-v1'
}

function Get-ScenarioCliIdentity([string] $Cli) {
    return Get-ScenarioObjectHash @{ Entry = [IO.Path]::GetFileName($Cli); Files = @(Get-ScenarioTreeManifest (Split-Path $Cli)) }
}

function Get-ScenarioGameIdentity([string] $Game) {
    $entry = Get-Item -LiteralPath $Game
    $root = if ($entry.PSIsContainer) { $entry.FullName } else { $entry.DirectoryName }
    # Include loose overrides, LPB/LSC, split archive volumes and the packed executable.
    return Get-ScenarioObjectHash @{ Entry = $entry.FullName; Files = @(Get-ScenarioTreeManifest $root) }
}

function Get-ScenarioPreparationInput([string] $Route, [string] $Until, [string] $CliHash, [string] $GameHash) {
    return [ordered]@{
        Version = 1; CliHash = $CliHash; GameHash = $GameHash
        RouteHash = Get-ScenarioObjectHash (Get-Content -LiteralPath $Route -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable)
        Until = $Until
        Options = @('--fresh', '--fast', '--quiet-pages', '--steps', '100000000', '--time-ms', '36000000')
    }
}

function Test-ScenarioPreparedFiles([string] $Directory, [string] $SaveDirectory) {
    try {
        $report = Get-Content -LiteralPath (Join-Path $Directory 'prepare.json') -Raw -Encoding utf8 | ConvertFrom-Json
        return $report.Route.Completed -eq $true -and !$report.Route.Failure -and !$report.Errors.Count -and
            !@($report.Unimplemented | Where-Object { $_.Kind -in @('cmd', 'func', 'event') }).Count -and
            (Test-Path -LiteralPath (Join-Path $SaveDirectory 'save.dat') -PathType Leaf)
    } catch { return $false }
}

function Restore-ScenarioPreparation($Request, [string] $CacheDirectory, [switch] $ForcePrepare) {
    if ($ForcePrepare) { return $null }
    $entry = Join-Path $CacheDirectory $Request.Key
    try {
        $manifest = Get-Content -LiteralPath (Join-Path $entry 'manifest.json') -Raw -Encoding utf8 | ConvertFrom-Json
        if ($manifest.Version -ne 1 -or $manifest.Key -ne $Request.Key -or $manifest.Generation -cnotmatch '^[0-9a-f]{32}$') { return $null }
        $artifacts = Join-Path $entry $manifest.Generation
        if ((Get-ScenarioObjectHash @(Get-ScenarioTreeManifest $artifacts)) -ne $manifest.ArtifactsHash -or
            !(Test-ScenarioPreparedFiles $artifacts (Join-Path $artifacts 'saves'))) { return $null }
    } catch { return $null }
    # Never let a Player process mutate the shared checkpoint or its permanent status.
    Copy-Item -LiteralPath (Join-Path $artifacts 'saves') -Destination $Request.SaveDirectory -Recurse
    foreach ($name in 'prepare.json', 'prepare.log', 'prepare.stderr.txt') {
        Copy-Item -LiteralPath (Join-Path $artifacts $name) -Destination (Join-Path $Request.Directory $name)
    }
    return [pscustomobject]@{ Mode = 'hit'; Key = $Request.Key; ExitCode = 0; Watchdog = $false; WallMs = 0;
        OriginalWallMs = $manifest.WallMs; CacheSource = $artifacts; Report = (Join-Path $Request.Directory 'prepare.json') }
}

function Publish-ScenarioPreparation($Request, [string] $CacheDirectory) {
    if (!(Test-ScenarioPreparedFiles $Request.Directory $Request.SaveDirectory)) { throw 'Cannot cache an incomplete preparation.' }
    $route = Get-Content -LiteralPath (Join-Path $Request.Directory 'input-route.json') -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
    if ((Get-ScenarioObjectHash $route) -ne $Request.Input.RouteHash) { throw 'Route snapshot changed during preparation.' }
    $entry = Join-Path $CacheDirectory $Request.Key
    $generation = [guid]::NewGuid().ToString('N')
    $artifacts = Join-Path $entry $generation
    New-Item -ItemType Directory -Force $artifacts | Out-Null
    Copy-Item -LiteralPath $Request.SaveDirectory -Destination (Join-Path $artifacts 'saves') -Recurse
    foreach ($name in 'prepare.json', 'prepare.log', 'prepare.stderr.txt', 'input-route.json') {
        Copy-Item -LiteralPath (Join-Path $Request.Directory $name) -Destination (Join-Path $artifacts $name)
    }
    $manifest = [ordered]@{ Version = 1; Key = $Request.Key; Generation = $generation; CreatedUtc = [DateTime]::UtcNow.ToString('O');
        Input = $Request.Input; Cli = $Request.Cli; Game = $Request.Game; WallMs = $Request.Preparation.WallMs;
        ArtifactsHash = Get-ScenarioObjectHash @(Get-ScenarioTreeManifest $artifacts) }
    $temporary = Join-Path $entry "$generation.json"
    $manifest | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $temporary -Encoding utf8
    # Publish only a complete immutable generation. Concurrent readers keep their old generation.
    [IO.File]::Move($temporary, (Join-Path $entry 'manifest.json'), $true)
}

function Start-ScenarioProcess([string] $Program, [string[]] $Arguments, [string] $Directory, [string] $TemporaryDirectory) {
    $start = [Diagnostics.ProcessStartInfo]::new($Program)
    $start.WorkingDirectory = $Directory
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = Join-Path $TemporaryDirectory 'bundle-cache'
    $start.Environment['TEMP'] = $TemporaryDirectory
    $start.Environment['TMP'] = $TemporaryDirectory
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    return [pscustomobject]@{ Process = $process; Watch = [Diagnostics.Stopwatch]::StartNew();
        Stdout = $process.StandardOutput.ReadToEndAsync(); Stderr = $process.StandardError.ReadToEndAsync() }
}

function Complete-ScenarioProcess($Run, [bool] $Timeout, [string] $Stdout, [string] $Stderr) {
    try {
        if ($Timeout -and !$Run.Process.HasExited) { $Run.Process.Kill($true) }
        $Run.Process.WaitForExit()
        [IO.File]::WriteAllText($Stdout, $Run.Stdout.GetAwaiter().GetResult())
        [IO.File]::WriteAllText($Stderr, $Run.Stderr.GetAwaiter().GetResult())
        return [pscustomobject]@{ ExitCode = $Run.Process.ExitCode; Watchdog = $Timeout; WallMs = $Run.Watch.ElapsedMilliseconds }
    } finally { $Run.Process.Dispose() }
}

function Invoke-ScenarioPreparations([object[]] $Requests, [int] $Concurrency, [int] $WallSeconds,
    [string] $CacheDirectory, [string] $OutputDirectory, [switch] $ForcePrepare) {
    $pending = [Collections.Generic.Queue[object]]::new()
    foreach ($request in $Requests) {
        $request.Preparation = Restore-ScenarioPreparation $request $CacheDirectory -ForcePrepare:$ForcePrepare
        if ($null -eq $request.Preparation) { $pending.Enqueue($request) }
        else { Write-Host "prepare HIT $($request.Name)" }
    }
    $running = [Collections.Generic.List[object]]::new()
    try {
        while ($pending.Count -or $running.Count) {
            while ($pending.Count -and $running.Count -lt $Concurrency) {
                $request = $pending.Dequeue()
                $arguments = @('trace', $request.Game, '--route', $request.Route) + @($request.Input.Options) + @(
                    '--wall-seconds', "$WallSeconds", '--save-dir', $request.SaveDirectory, '--coverage', (Join-Path $request.Directory 'prepare.json'))
                if ($request.Input.Until) { $arguments += @('--route-until', $request.Input.Until) }
                $run = Start-ScenarioProcess $request.Cli $arguments $request.Directory $OutputDirectory
                $running.Add([pscustomobject]@{ Request = $request; Run = $run })
                Write-Host "prepare RUN $($request.Name) ($($running.Count)/$Concurrency)"
            }
            if ($running.Count) { [void]$running[0].Run.Process.WaitForExit(100) }
            foreach ($work in @($running.ToArray())) {
                $timeout = !$work.Run.Process.HasExited -and $work.Run.Watch.Elapsed.TotalSeconds -ge ($WallSeconds + 15)
                if (!$work.Run.Process.HasExited -and !$timeout) { continue }
                $request = $work.Request
                $result = Complete-ScenarioProcess $work.Run $timeout (Join-Path $request.Directory 'prepare.log') (Join-Path $request.Directory 'prepare.stderr.txt')
                [void]$running.Remove($work)
                if (!$result.ExitCode -and !(Test-ScenarioPreparedFiles $request.Directory $request.SaveDirectory)) { $result.ExitCode = 1 }
                $request.Preparation = [pscustomobject]@{ Mode = 'generated'; Key = $request.Key; ExitCode = $result.ExitCode;
                    Watchdog = $result.Watchdog; WallMs = $result.WallMs; Report = (Join-Path $request.Directory 'prepare.json') }
                Write-Host "prepare END $($request.Name) exit=$($result.ExitCode) wallMs=$($result.WallMs)"
            }
        }
    } finally {
        foreach ($work in $running) {
            if (!$work.Run.Process.HasExited) { $work.Run.Process.Kill($true); $work.Run.Process.WaitForExit() }
            $work.Run.Process.Dispose()
        }
    }
    # Recheck inputs before publishing: a build or resource edit during the run must not be cached.
    foreach ($group in $Requests | Group-Object Cli) {
        if ((Get-ScenarioCliIdentity $group.Name) -ne $group.Group[0].Input.CliHash) { throw 'CLI outputs changed during preparation; rerun after the build completes.' }
    }
    foreach ($group in $Requests | Group-Object Game) {
        if ((Get-ScenarioGameIdentity $group.Name) -ne $group.Group[0].Input.GameHash) { throw 'Game files changed during preparation; rerun with stable inputs.' }
    }
    foreach ($request in $Requests) {
        if ($request.Preparation.Mode -eq 'generated' -and !$request.Preparation.ExitCode -and !$request.Preparation.Watchdog) {
            Publish-ScenarioPreparation $request $CacheDirectory
        }
        $request.Preparation | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $request.Directory 'preparation.json') -Encoding utf8
    }
}
