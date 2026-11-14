param([Parameter(Mandatory)] [string] $OutputDirectory)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scenario-preparation.ps1')
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new fixture directory.' }
New-Item -ItemType Directory $OutputDirectory | Out-Null
$checks = [Collections.Generic.List[string]]::new()
function Assert-Preparation([bool] $Condition, [string] $Name) {
    if (!$Condition) { throw "Failed: $Name" }
    $checks.Add($Name)
}
function Write-Fixture([string] $Path, [string] $Content) {
    New-Item -ItemType Directory -Force (Split-Path $Path) | Out-Null
    [IO.File]::WriteAllText($Path, $Content)
}

$debug = Join-Path $OutputDirectory 'Debug/lmplayer.exe'
$release = Join-Path $OutputDirectory 'Release/lmplayer.exe'
$epoch = [DateTime]::UtcNow.AddDays(-1)
foreach ($configuration in 'Debug', 'Release') {
    foreach ($name in 'lmplayer.exe', 'lmplayer.dll', 'LiveMaker.Core.dll', 'lmplayer.runtimeconfig.json') {
        $path = Join-Path $OutputDirectory "$configuration/$name"
        Write-Fixture $path 'one'
        [IO.File]::SetLastWriteTimeUtc($path, $epoch.AddMinutes($(if ($configuration -eq 'Release') { 2 } else { 1 })))
    }
}
Assert-Preparation ((Resolve-ScenarioCli '' $debug $release) -eq $release) 'Prefer current Release'
[IO.File]::SetLastWriteTimeUtc((Join-Path (Split-Path $debug) 'lmplayer.runtimeconfig.json'), $epoch.AddMinutes(30))
Assert-Preparation ((Resolve-ScenarioCli '' $debug $release) -eq $release) 'Older configuration-specific JSON does not hide up-to-date Release assemblies'
Assert-Preparation ((Resolve-ScenarioCli $debug $debug $release) -eq $debug) 'Honor explicit CLI'
$debugCore = Join-Path (Split-Path $debug) 'LiveMaker.Core.dll'
[IO.File]::SetLastWriteTimeUtc($debugCore, $epoch.AddMinutes(3))
Assert-Preparation ((Resolve-ScenarioCli '' $debug $release) -eq $debug) 'New Debug Core invalidates Release preference even with an unchanged apphost'
Assert-Preparation ((Resolve-ScenarioCli '' $debug "$OutputDirectory/missing.exe") -eq $debug) 'Fall back when Release is absent'

$cliHash = Get-ScenarioCliIdentity $debug
$stamp = [IO.File]::GetLastWriteTimeUtc($debugCore)
Write-Fixture $debugCore 'two'
[IO.File]::SetLastWriteTimeUtc($debugCore, $stamp)
$changedCli = Get-ScenarioCliIdentity $debug
Assert-Preparation ($cliHash -ne $changedCli) 'Dependency bytes invalidate the key despite equal size and timestamp'

$game = Join-Path $OutputDirectory 'game/Game.exe'
Write-Fixture $game 'archive'
Write-Fixture "$OutputDirectory/game/Game.001" 'split-volume'
Write-Fixture "$OutputDirectory/game/runimage/start.lsc" 'script-A'
$gameHash = Get-ScenarioGameIdentity $game
Write-Fixture "$OutputDirectory/game/runimage/start.lsc" 'script-B'
$changedGame = Get-ScenarioGameIdentity $game
Assert-Preparation ($gameHash -ne $changedGame) 'Loose script bytes invalidate a packed-game cache'
Write-Fixture "$OutputDirectory/game/Game.001" 'changed-volume'
Assert-Preparation ($changedGame -ne (Get-ScenarioGameIdentity $game)) 'Split volume changes invalidate the cache'
$beforeDelete = Get-ScenarioGameIdentity $game
Remove-Item -LiteralPath "$OutputDirectory/game/runimage/start.lsc"
Assert-Preparation ($beforeDelete -ne (Get-ScenarioGameIdentity $game)) 'Removed game files invalidate the cache'

$route = Join-Path $OutputDirectory 'route.json'
Write-Fixture $route '{"name":"test","steps":[{"id":"one","select":"A"},{"id":"two","select":"B"}]}'
$input = Get-ScenarioPreparationInput $route 'two' $cliHash $gameHash
$key = Get-ScenarioObjectHash $input
Write-Fixture $route '{ "steps": [ {"select":"A","id":"one"}, {"select":"B","id":"two"} ], "name":"test" }'
Assert-Preparation ($key -eq (Get-ScenarioObjectHash (Get-ScenarioPreparationInput $route 'two' $cliHash $gameHash))) 'JSON key order and formatting do not cause false misses'
Assert-Preparation ($key -ne (Get-ScenarioObjectHash (Get-ScenarioPreparationInput $route 'one' $cliHash $gameHash))) 'prepareUntil participates in the key'
Assert-Preparation ($key -ne (Get-ScenarioObjectHash (Get-ScenarioPreparationInput $route 'two' $changedCli $gameHash))) 'Changed CLI produces a different preparation key'
Assert-Preparation ($key -ne (Get-ScenarioObjectHash (Get-ScenarioPreparationInput $route 'two' $cliHash $changedGame))) 'Changed game produces a different preparation key'
Write-Fixture $route '{"name":"test","steps":[{"id":"two","select":"B"},{"id":"one","select":"A"}]}'
Assert-Preparation ($key -ne (Get-ScenarioObjectHash (Get-ScenarioPreparationInput $route 'two' $cliHash $gameHash))) 'Step array order remains significant'

$source = Join-Path $OutputDirectory 'prepared'
$cache = Join-Path $OutputDirectory 'cache'
Write-Fixture "$source/saves/save.dat" 'immutable-checkpoint'
Write-Fixture "$source/prepare.json" '{"Route":{"Completed":true},"Errors":[],"Unimplemented":[]}'
Write-Fixture "$source/prepare.log" 'completed'
Write-Fixture "$source/prepare.stderr.txt" ''
Write-Fixture $route '{"name":"test","steps":[{"id":"one","select":"A"},{"id":"two","select":"B"}]}'
Copy-Item -LiteralPath $route -Destination "$source/input-route.json"
$request = [pscustomobject]@{ Key = $key; Input = $input; Cli = $debug; Game = $game; Directory = $source;
    SaveDirectory = "$source/saves"; Preparation = [pscustomobject]@{ WallMs = 123 } }
Publish-ScenarioPreparation $request $cache
$destination = Join-Path $OutputDirectory 'restored'
New-Item -ItemType Directory $destination | Out-Null
$restore = [pscustomobject]@{ Key = $key; Directory = $destination; SaveDirectory = "$destination/saves" }
$hit = Restore-ScenarioPreparation $restore $cache
Assert-Preparation ($hit.Mode -eq 'hit' -and $hit.OriginalWallMs -eq 123) 'Restore a complete preparation with provenance'
Write-Fixture "$destination/saves/save.dat" 'player-mutated-status'
Assert-Preparation ((Get-Content -LiteralPath "$($hit.CacheSource)/saves/save.dat" -Raw) -eq 'immutable-checkpoint') 'Player save writes cannot modify the shared cache'
Assert-Preparation ($null -eq (Restore-ScenarioPreparation $restore $cache -ForcePrepare)) 'ForcePrepare bypasses a valid cache'

$originalRoute = Get-Content -LiteralPath "$source/input-route.json" -Raw
Write-Fixture "$source/input-route.json" '{"name":"changed","steps":[]}'
$rejected = $false
try { Publish-ScenarioPreparation $request $cache } catch { $rejected = $true }
Assert-Preparation $rejected 'Edited route snapshots cannot be published under an earlier key'
Write-Fixture "$source/input-route.json" $originalRoute

$manifest = Join-Path $cache "$key/manifest.json"
$before = (Get-FileHash -LiteralPath $manifest).Hash
Write-Fixture "$source/prepare.json" '{"Route":{"Completed":false},"Errors":[],"Unimplemented":[]}'
$rejected = $false
try { Publish-ScenarioPreparation $request $cache } catch { $rejected = $true }
Assert-Preparation ($rejected -and (Get-FileHash -LiteralPath $manifest).Hash -eq $before) 'Incomplete replay cannot replace a successful cache'
Write-Fixture "$($hit.CacheSource)/saves/save.dat" 'corrupted-checkpoint'
Assert-Preparation ($null -eq (Restore-ScenarioPreparation $restore $cache)) 'Corrupt save bytes cause a miss'
Write-Fixture "$source/prepare.json" '{"Route":{"Completed":true},"Errors":[],"Unimplemented":[]}'
Publish-ScenarioPreparation $request $cache
$published = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
Assert-Preparation ($published.Generation -ne (Split-Path $hit.CacheSource -Leaf)) 'Regeneration atomically points to a new immutable generation'
$restore.Key = 'interrupted'
Write-Fixture "$cache/interrupted/partial/saves/save.dat" 'partial'
Assert-Preparation ($null -eq (Restore-ScenarioPreparation $restore $cache)) 'Unpublished partial generations are never hits'
$restore.Key = $key
Write-Fixture $manifest '{broken'
Assert-Preparation ($null -eq (Restore-ScenarioPreparation $restore $cache)) 'Malformed manifest causes a miss'

@{ Passed = $checks.Count; Checks = @($checks) } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'checks.json') -Encoding utf8
Write-Host "Preparation regression checks passed: $($checks.Count)"
