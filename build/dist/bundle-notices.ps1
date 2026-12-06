# Audit the actual publish .deps.json and SDK bundler inputs (after ILLink/R2R).
# The restore graph alone would, for example, incorrectly credit Cyotek to the trimmed Player.
function Write-BundleNotices([string] $Audit, [string] $Release, $Ffmpeg, [string] $FfmpegSource) {
    $sources = Import-PowerShellDataFile (Join-Path $PSScriptRoot 'notice-sources.psd1')
    $credits = [ordered]@{}
    $bundles = [ordered]@{}
    $licenseDir = (New-Item -ItemType Directory (Join-Path $Release 'licenses')).FullName
    foreach ($project in 'LiveMaker.Player', 'LiveMaker.Cli') {
        $files = @{}
        foreach ($line in Get-Content -LiteralPath "$Audit/$project.bundle.txt") {
            $name, $physical = $line.Split('|', 2)
            $files.Add($name, $physical)
        }
        $app = if ($project -eq 'LiveMaker.Player') { 'LiveMaker.Player' } else { 'lmplayer' }
        $depsFile = $files["$app.deps.json"]
        $deps = Get-Content -LiteralPath $depsFile -Raw | ConvertFrom-Json -AsHashtable
        $restore = Get-Content -LiteralPath "$Audit/$project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
        if (!$deps.runtimeTarget.name.EndsWith('/win-x64')) { throw "Wrong RID for $app" }
        $claimed = @{}
        $libs = [ordered]@{}
        foreach ($entry in $deps.targets[$deps.runtimeTarget.name].GetEnumerator()) {
            $key = $entry.Key
            $id, $ver = $key.Split('/')
            $type = $deps.libraries[$key].type
            $dlls = @(foreach ($group in 'runtime', 'native') {
                foreach ($path in $entry.Value[$group].Keys) {
                    $dll = [IO.Path]::GetFileName($path)
                    if (!$files.ContainsKey($dll)) { throw "$app lists $key/$dll but it is not a bundle input" }
                    $claimed.Add($dll, $key)
                    $dll
                }
            })
            $libs[$key] = @($dlls | Sort-Object)
            if ($type -eq 'project') { continue }
            if ($type -eq 'runtimepack' -and $id -eq 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64') {
                $id = $id.Substring('runtimepack.'.Length)
                $package = "$id/$ver"
            } elseif ($type -eq 'package' -and $sources.ContainsKey($key)) { $package = $key }
            else { throw "Unreviewed published component $key ($type)" }
            $dir = @($restore.packageFolders.Keys | ForEach-Object { Join-Path $_ $package.ToLowerInvariant() } |
                Where-Object { Test-Path -LiteralPath $_ -PathType Container })[0]
            if (!$dir) { throw "Missing exact restored package: $package" }
            if (!$credits.Contains($package)) {
                if ($type -eq 'runtimepack') {
                    $metadata = ([xml](Get-Content -LiteralPath "$dir/$id.nuspec" -Raw)).package.metadata
                    Copy-Item -LiteralPath "$dir/LICENSE.TXT" -Destination "$licenseDir/dotnet-LICENSE.txt"
                    Copy-Item -LiteralPath "$dir/THIRD-PARTY-NOTICES.TXT" -Destination "$licenseDir/dotnet-THIRD-PARTY-NOTICES.txt"
                    $source = @('MIT (runtime and single-file host); see licenses/dotnet-LICENSE.txt and licenses/dotnet-THIRD-PARTY-NOTICES.txt', "$($metadata.repository.url)/tree/$($metadata.repository.commit)")
                } else { $source = $sources[$key] }
                $text = if ($source.Count -gt 2) { [IO.File]::ReadAllText((Join-Path $dir $source[2])).TrimEnd() }
                $credits[$package] = @{ License = $source[0]; Source = $source[1]; Text = $text; Apps = @() }
            }
            $credits[$package].Apps += "$app.exe"
        }
        # The SDK generates one composite native-image DLL in addition to deps.json's assemblies.
        $claimed.Add("$app.r2r.dll", 'ReadyToRun composite')
        $diff = Compare-Object @($claimed.Keys | Sort-Object) @($files.Keys -like '*.dll' | Sort-Object)
        if ($diff) { throw "Unaccounted bundle DLLs for ${app}: $($diff.InputObject -join ', ')" }
        if ($files.ContainsKey('raylib.dll')) {
            $native = Get-Item -LiteralPath $files['raylib.dll']
            if ($native.VersionInfo.FileVersion -ne '6.0.0' -or !$libs.Contains('Raylib-cs/8.1.0')) { throw 'Review native raylib notices for this build.' }
            $hash = (Get-FileHash -LiteralPath $native.FullName).Hash
            if ((Get-FileHash -LiteralPath "$Release/raylib.dll").Hash -cne $hash) { throw 'Shipped raylib.dll differs from the audited publish input.' }
            $credits['raylib/6.0'] = @{ License = 'Zlib; includes GLFW and embedded libraries (see below)'; Source = 'https://github.com/raysan5/raylib/tree/6.0'; Apps = @("$app.exe (raylib.dll, SHA256 $hash)") }
        }
        $bundles["$app.exe"] = [ordered]@{ depsSha256 = (Get-FileHash -LiteralPath $depsFile).Hash; composite = "$app.r2r.dll"; libraries = $libs }
    }
    foreach ($key in @($sources.Keys) + 'raylib/6.0') {
        if (!$credits.Contains($key)) { throw "Published components changed; review attribution text for $key." }
    }
    $lines = @('LiveMaker 3 Player - third-party software in the Windows x64 distribution',
        'Managed bundle inventory: build-info.json. Upstream source and license references follow.', '',
        "FFmpeg $($Ffmpeg.Version) (libavcodec, libavformat, libavutil, libswscale, libswresample)",
        '  Copyright (c) the FFmpeg developers; LGPL-2.1-or-later, without warranty. See licenses/ffmpeg/COPYING.LGPLv2.1.',
        "  Source: https://ffmpeg.org/releases/ffmpeg-$($Ffmpeg.Version).tar.xz ($($Ffmpeg.Tag), $($Ffmpeg.Commit))",
        "  Corresponding source, toolchain runtime sources, patches and build scripts: see SOURCE-URLS.txt in the dev 7z, or $FfmpegSource alongside the release ZIP.",
        '  Replaceable shared libraries loaded in-process from media/. No external codec libraries; GPL, nonfree and version3 disabled.',
        '  Exact library versions and configure switches: licenses/ffmpeg/build.txt. Upstream licensing summary: licenses/ffmpeg/LICENSE.md.',
        '  This software is based in part on the work of the Independent JPEG Group. No local modifications to FFmpeg or its IJG sources.',
        '  In-tree third-party code, authors and terms (including IJG, BSD, MIT, ISC, Zlib and Boost): licenses/ffmpeg/embedded-NOTICES.txt.',
        '  MinGW-w64 14.0.0 CRT/headers (permissive notices and Wine LGPL-2.1-or-later headers): licenses/ffmpeg/COPYING.MinGW-w64-runtime.txt.',
        '  GCC 16.2.0 runtime support: GPL-3.0-or-later WITH GCC-exception-3.1; see LICENSE and licenses/ffmpeg/COPYING.RUNTIME.',
        "  w64devkit build recipe: https://github.com/skeeto/w64devkit/tree/$($Ffmpeg.ToolchainCommit). Windows system DLLs are supplied by the OS.", '')
    foreach ($key in ($credits.Keys | Sort-Object)) {
        $c = $credits[$key]
        $lines += @($key, "  License: $($c.License)", "  Included in: $($c.Apps -join ', ')", "  Source: $($c.Source)")
        if ($c.Text) { $lines += $c.Text }
        $lines += ''
    }
    $lines += [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'attributions.txt'))
    [IO.File]::WriteAllText("$Release/THIRD-PARTY-NOTICES.txt", (($lines -join "`n") -replace '\r?\n', "`r`n"), [Text.UTF8Encoding]::new($true))
    return $bundles
}
