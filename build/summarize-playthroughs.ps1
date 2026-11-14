param(
    [Parameter(Mandatory)] [string[]] $Reports,
    [Parameter(Mandatory)] [string] $Output
)
$ErrorActionPreference = 'Stop'
$groups = @{}
$routes = foreach ($path in $Reports) {
    $report = Get-Content $path -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
    $coverage = $report.Coverage
    $game = if ($coverage.PageSegments.Available.ContainsKey('000030CF.lsb@399:0')) { 'sample' } else { 'official' }
    if (!$groups.ContainsKey($game)) {
        $groups[$game] = @{
            Pages = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            Scripts = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            TotalPages = $coverage.PageSegments.Total; TotalScripts = $coverage.Scripts.Total
        }
    }
    foreach ($key in $coverage.PageSegments.Executed.Keys) { [void]$groups[$game].Pages.Add($key) }
    foreach ($key in $coverage.Scripts.Executed.Keys) { [void]$groups[$game].Scripts.Add($key) }
    [ordered]@{
        Game = $game; Route = $report.Route.Name; Completed = $report.Route.Completed; Report = [IO.Path]::GetFullPath($path)
        Instructions = $report.Instructions; VirtualTimeMs = $report.VirtualTimeMs; UpdateSeconds = $report.ElapsedSeconds
        DisplayedPages = $report.DisplayedPages; NewPages = $report.NewPages
        UniquePages = $coverage.PageSegments.Covered; TotalPages = $coverage.PageSegments.Total
        Scripts = $coverage.Scripts.Covered; Errors = @($report.Errors).Count
        Unimplemented = @($report.Unimplemented | Where-Object { $_.Kind -in @('cmd', 'func', 'event') }).Count
        ResourceDiagnostics = @($report.Unimplemented | Where-Object { $_.Kind -eq 'resource' })
        AllDiagnostics = @($report.Unimplemented)
        Checkpoints = @($report.Route.Events | Where-Object { $null -ne $_.Slot })
        FinalWatches = $report.Route.Events[-1].Watches
    }
}
$unions = foreach ($game in $groups.Keys | Sort-Object) {
    $group = $groups[$game]
    [ordered]@{ Game = $game; Pages = $group.Pages.Count; TotalPages = $group.TotalPages;
        Scripts = $group.Scripts.Count; TotalScripts = $group.TotalScripts; PageKeys = @($group.Pages | Sort-Object) }
}
@{ Routes = @($routes); Unions = @($unions) } | ConvertTo-Json -Depth 30 | Set-Content $Output -Encoding utf8
$unions | ForEach-Object { [pscustomobject]$_ } | Select-Object Game, Pages, TotalPages, Scripts, TotalScripts
