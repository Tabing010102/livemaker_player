# LiveMaker 3 Player

**This project is developed with AI assistance and is still in alpha.**

An open-source, cross-locale reimplementation of the LiveMaker 3 player in
C# / .NET 10. The project aims to read original CP932 resources, render Unicode
text without a Japanese system locale, and support VNTT JSON translation
catalogs and resource overrides.

**Disclaimer:** This is an independent project with no affiliation with the LiveMaker
developers. It includes no assets from any game. Use the player only with games
you have legally obtained.

**Status:** working Windows x64 and macOS player, format/translation CLI, script VM,
original save import, Cinema/Motion, text/history and controls. The repository
includes Windows distribution packaging, a macOS app build and two-game scenario automation. Start with the
[documentation index / 开发文档索引](docs/README.md) to find a format, a verified
compatibility finding, or the instructions for your subsystem.

## Run and publish

### macOS

Build from the repository root with the .NET 10 SDK selected by `global.json` and Apple's Command Line Tools.

```sh
dotnet run --project src/LiveMaker.Player -- "/path/to/Game.exe"
./build/publish-macos.sh
```

Double-click `artifacts/osx-arm64/LiveMaker Player.app` on Apple Silicon or
`artifacts/osx-x64/LiveMaker Player.app` on Intel and choose the game folder or EXE.
The script builds a self-contained app for the current Mac. Pass `osx-arm64` or
`osx-x64` to build for the other architecture. The app uses a local ad-hoc signature.

Extract a translation package before loading it. Drop its folder on the game window
or press **F6** and choose **Load a translation from another folder…**. For a terminal
launch, point `--translations` at the parent of the language folder:

```sh
dotnet run --project src/LiveMaker.Player -- "/path/to/Game.exe" \
  --translations "/path/to/translations" --lang zh-Hans
```

The player renders at Retina resolution, reads fonts from the system and user font
directories, and uses the Core Audio General MIDI bank when available. For video,
MP3 and WMA, install a compatible FFmpeg 8.1 shared build. The player checks its
`media/` directory, then the standard Homebrew `opt/ffmpeg/lib` location if there
is no bundled directory. Set `LM_FFMPEG_DIR` to select another library directory.
Global settings and logs live under `~/Library/Application Support/LiveMakerPlayer/`.
Game data defaults to `lmplayer_data/` in the game folder. Set `LM_DATA_DIR` to an
absolute path to keep both kinds of data under that directory. Command-line save
options take precedence for game data.
Press **F3** for the debug console. Open the variable inspector with `vars` or
**Tools → Variable inspector**, cache settings with `cache edit`, and session
snapshots with `snapshot` or **File → Session snapshots…**. **F8** opens
the font and text size window with live game preview. On Mac keyboards configured
for media keys, hold **Fn** with the function key.

### Windows

For a development build, download the win-x64 `.7z` from the `latest` prerelease.
It contains the Player, CLI and FFmpeg. Maintainers can refresh it manually under
**Actions → Publish Windows dev prerelease → Run workflow**.

```powershell
dotnet run --project src/LiveMaker.Player -- 'D:/Games/MyGame/Game.exe' `
  --timeout-ms 0

# End-user Windows ZIP, project and FFmpeg source ZIPs, manifest and SHA256SUMS.txt.
# Use a clean Git checkout, PowerShell 7.3+, the SDK in global.json and (cold build) 7-Zip.
./build/package-dist.ps1
# Self-contained Windows x64 executables, including native libraries.
./build/publish.ps1 -OutputDirectory 'D:/Releases/lmplayer'
# Optional Native AOT Player (requires Windows C++ toolchain; ships raylib.dll beside the EXE).
./build/publish.ps1 -NativeAot -OutputDirectory 'D:/Releases/lmplayer-aot'
```

For the **end-user distribution**, extract `LiveMakerPlayer-<version>-win-x64.zip`.
Drag a game EXE or folder onto **`LiveMaker.Player.exe`** in the extracted directory,
or run `.\LiveMaker.Player.exe 'D:\Games\MyGame'`. Double-clicking the Player opens
the launcher: choose **Open game…**, drop a game, or play a recent title. To switch
games while playing, use the F3 File menu or drop the next game on the window. The [Chinese user guide](build/dist/readme.zh-CN.txt)
ships as `使用说明.txt`. Translation/inspection commands are in `tools/lmplayer.exe`.
Global settings and logs live in `data/` beside `LiveMaker.Player.exe`. By default,
each game keeps its saves in `lmplayer_data/save/` inside the game folder. The font
index and snapshot hashes share `lmplayer_data/cache/` (`fonts.json` and `snapshot-sha256.json`).
Use `--save-mode player-data` to keep per-game data in `data/saves/<game-id>/`.

`package-dist.ps1` writes to the workspace `dist/` (`artifacts/dist/` in a standalone
checkout); `-OutputDirectory DIR -ScratchDirectory DIR` override the defaults. Ship the
binary ZIP, same-version `-source.zip` **and `-ffmpeg-source.zip`**, `*.manifest.json`
and `SHA256SUMS.txt` at the same download location. The manifest covers all three
archives and each unpacked file. Different versions can share
the directory and checksum file; existing releases are verified before adding another.
An intact release of the same commit is reused. For modified output or a different
commit with the same version, use a fresh directory. `publish.ps1` puts the executables in
`LiveMaker.Player/` and `LiveMaker.Cli/` (developer builds without the media package).

The distribution includes [FFmpeg](https://ffmpeg.org/) under LGPL-2.1-or-later.
The first build downloads the [pinned release and toolchain](build/dist/ffmpeg/lock.psd1)
and compiles them locally. Later builds verify and reuse `tmp/ffmpeg-cache/`
(`artifacts/ffmpeg-cache/` in a standalone checkout; override with `-FfmpegCacheDirectory DIR`).
Set `HTTPS_PROXY` if needed. [Source and rebuild instructions](build/dist/ffmpeg/README.txt)
are also included in the FFmpeg source ZIP.

No .NET runtime installation is required. The Player is a
Windows GUI executable; application output/errors go to
`data/logs/player.log`, or `--log FILE`. See the [data directory and fallback rules](docs/design/release.md#data-paths).
For a live Windows or macOS debug console, press **F3** or pass `--debug-console`.
F3 → Tools → **Agent control…** opens the local Agent control window. Interactive sessions enable `lmplayer ctl` by default; MCP and local HTTP are opt-in. Hidden runs keep control disabled unless `--control`, `--mcp`, `--mcp-http` or `LM_CONTROL=1` is supplied. See the [Agent Skill](docs/agent-skill/SKILL.md) for the CLI/MCP workflow.
Its menu bar runs the common actions as console commands; the command line has history, Tab completion and live usage hints.
Type `help` for commands and shortcuts, `help font` for examples, or `vars` (Ctrl+E) to open the variable inspector:
it browses by category, searches names or values (including array elements and, with a translation, original or translated text),
shows arrays and tables as grids, and can lock values for the session.
`lang zh` / `lang en` switches console UI language without changing the game translation. Select the console level in the drop-down or with `level`;
`filelevel` and `raylevel` control file and native logging independently. [Command and shortcut reference / 调试控制台](docs/debug-console.md)
`lmplayer.exe help` lists the CLI's archive, image, script, trace and VNTT commands.
Game resources and the optional MIDI SoundFont are supplied separately.

### Media export and replacement packs

The CLI can export every image, audio and video resource visible through the game VFS:

```powershell
lmplayer export-media 'D:\Games\MyGame\Game.exe' 'D:\Work\MyGame-media' --overwrite
lmplayer import-media 'D:\Games\MyGame\Game.exe' 'D:\Work\MyGame-media' 'D:\Work\MyGame-hd' --fit contain --overwrite
```

`export-media` writes `media-manifest.json`. GAL stills become PNG (or BMP with
`--image-format bmp`); animated GAL files become a `.gal.frames` directory with
lossless PNG frames and exact delays. Common image, audio and video files are copied
without transcoding. `import-media` matches by relative directory and filename stem,
copies into `files/`, and writes `assets.json` and `import-media-report.json`.
`assets.json` requires `"version": 1`. The default fit mode is `contain`; you can
also choose `cover` or `native`. The source game stays read-only.

Independent packs can be layered at launch, in the order listed (the first matching
pack wins):

```powershell
LiveMaker.Player.exe 'D:\Games\MyGame\Game.exe' `
  --asset-pack 'D:\Work\MyGame-hd' --asset-pack 'D:\Work\MyGame-alt'
```

The F3 console command `assets [list|add PATH|remove ID|clear]` and the F3
Localization → Media packs menu manage the same per-game `assetPacks` setting.
F9 and the file-change poll rebuild the pack index and invalidate media caches. A
translation package may also contain `files/` media overrides; those are below all
independent packs and above loose/VF game files.

### MIDI sound banks

- **Windows default:** no audio option is needed. `--midi-bank auto` checks
  `--soundfont FILE.sf2` / `LM_SOUNDFONT`, then `soundfonts/*.sf2` beside the Player,
  the game's `soundfonts/*.sf2`, and SF2 files directly in the game directory, in that order.
  Each directory is sorted by ordinal filename. Finally it reads the installed Windows
  `System32/drivers/gm.dls`, converting it only in memory. `--midi-bank system` selects
  that source directly, overriding an SF2 environment setting.
- **Your own SF2:** pass `--soundfont 'D:/Fonts/GeneralUser-GS.sf2'`, set `LM_SOUNDFONT`,
  or place an SF2 in the Player's `soundfonts` directory. `--midi-bank FILE.sf2` selects
  exactly that file. Optional release packaging uses
  `./build/publish.ps1 -SoundFont FILE.sf2 -SoundFontLicense LICENSE.txt -OutputDirectory DIR`.
  Both the bank and its license go into `LiveMaker.Player/soundfonts/` and the manifest.
- **Silent MIDI:** `--midi-bank none` disables MIDI synthesis while keeping its playback
  clock and other audio active. If no usable bank is found, the same fallback is logged
  once. `--no-audio` instead disables the output device for all formats.

The selected source is recorded in `player.log`. Default releases contain no sound bank;
Windows system files and converted system banks are never bundled or written to disk.
DLS playback uses dry synthesis to approximate Microsoft GS Wavetable Synth; SF2 playback
keeps MeltySynth's default effects. This is not waveform-identical emulation of the Windows
MIDI driver. MIDI seeks restore controller/program/pitch state without replaying old notes,
so a deep save can resume without synthesizing the entire skipped song.
See [audio.md](docs/design/audio.md) for conversion limits and listening experiments.

WAV/OGG/MIDI playback uses bounded background PCM prefetch. Video, WMA and MP3
work out of the box in the Windows ZIP: the Player decodes VFS bytes in memory
using FFmpeg.AutoGen 8.1.0 and the five FFmpeg 8.1.3 shared DLLs in `media/`.
To use a compatible build, set `LM_FFMPEG_DIR` to its DLL directory before launch.
The Player checks the library ABIs and never searches `PATH` for FFmpeg.
See [video.md](docs/design/video.md) for configuration and timing limits.
LivePixelFont `.lft` loading and rendering is available, with the remaining
real-sample validation boundary documented in [lft.md](docs/formats/lft.md).

F11 or Alt+Enter toggles borderless fullscreen. Ctrl+Plus/Minus changes the
window scale (50%, 75%, 100%, 150%, 200%). Escape belongs to the game's own UI.
**F4** cycles the title bar through frame statistics (including 1% low FPS), VM, .NET runtime, and back to the game title.
The interactive title shows the actual fitted framebuffer scale when it differs from 100%, then any non-default game speed, then the performance page.
Try `fps 30`, `vsync on`, `speed 2`, `perf 2` in F3; F4 measures real frames and VM ticks per wall second. Device audio and external movies keep their tempo.
Alt+F4 closes the window. [性能指标说明](docs/debug-console.md#f4性能标题)
F6 opens the localization panel; **Load a translation from another folder…** or drop a translation folder on the game window.
The Player remembers external packages and your selected language for this game. F7 cycles languages. **F8 opens the font dialog**: click to preview, double-click or press Enter to confirm,
or press Esc to cancel. The player remembers your choice for each game language. Shift+F8 cycles fonts. F9 reloads
translations, and F10 toggles layout bounds. **F12** and `shot` save a PNG under `screenshots/` in the game's data directory.
Use **F3 → File → Save screenshot as…** or `shot "file.png"` to choose another destination.
The initial title comes from the project; logical coordinates and letterboxing
are preserved when resizing. Windows uses a PerMonitorV2 DPI manifest.

### Player options

Run `LiveMaker.Player.exe --help --log help.txt` for the complete registry.
The options below use milliseconds and zero-based save slots/menu indices.

| Purpose | Options |
| --- | --- |
| Game resources | `--encoding cp932`, `--lang LANG`, `--translations DIR`, `--asset-pack DIR` (repeatable), `--font NAME`, `--soundfont FILE`, `--midi-bank auto\|system\|none\|FILE`, `--no-audio` |
| Saves | `--save-mode game-data\|player-data\|game-native` or `--save-dir DIR`, `--load-slot N` |
| Window | `--fullscreen`, `--scale 0.5\|0.75\|1\|1.5\|2`, `--width N`, `--height N`, `--inactive project\|pause\|continue` |
| Bounded execution | `--timeout-ms N` (interactive play: unlimited; automation: 60000 ms unless the scenario sets its own limit; 0 disables the option), `--wall-timeout-ms N`, `--max-frames N` |
| Automation | `--hidden`, `--virtual-time`, `--frame-ms N`, `--auto-click`, `--click-interval-ms N`, `--auto-click-after-ms N` |
| Captures | `--captures DIR`, `--capture-at-ms N,N,...`, `--stop-after-pages N`, `--screenshot-ms N` |
| Scenario/report | `--scenario FILE`, `--l10n-actions FILE.json`, `--report FILE`, `--coverage`, `--log FILE` |
| Debug, logging and Agent control | `--debug-console`, `--console-lang zh\|en`, `--control`, `--no-control`, `--control-readonly`, `--mcp`, `--mcp-http`, `--mcp-http-port N`, `--log-level`, `--file-log-level`, `--raylib-log-level`. Logging levels accept `trace/debug/info/warn/error`; Agent endpoints are local and token-authenticated. |
| Performance | `--perf-title off\|1\|2\|3` (interactive only), `--perf-log FILE.jsonl`, `--perf-interval-ms N` (default 5000), `--font-cache DIR` |
| Cache tier and idle time | `--cache-preset 32\|64\|128\|256\|512` (default 128); `--cache-idle-seconds N` (default 30; 0 disables, otherwise 5–3600) |
| Individual budgets (MiB; override the tier) | `--image-cache-mb 128`, `--texture-cache-mb 128`, `--audio-cache-mb 64`, `--font-atlas-mb 16` |

Legacy spellings remain supported: `--exit-ms`, `--frames`, `--click-ms`,
`--capture-dir`, `--capture-times`, `--exit-after-pages`. `--screenshot-ms`
captures once then exits unless a page limit was also requested. Normal automated
captures include `title.png` and `page-NNN.png`; scenarios capture explicit steps.
Without `--captures` or a page limit, ordinary play skips automatic page GPU readbacks.
Open **F3 → Game → Cache → Cache settings…** (`cache edit`) to compare budgets with current and pinned use. Live resources remain pinned even above budget. For eviction, the JSONL measurement contract and bounded soak runs see the [performance reference](docs/design/performance.md).

### Scripted acceptance

```powershell
./build/run-scenarios.ps1 -SampleGame 'D:/Games/MyGame' `
  -OfficialDirectory 'D:/TestResources/official' -OutputDirectory 'D:/Evidence/scenarios'

./build/smoke-publish.ps1 -PublishDirectory 'D:/Releases/lmplayer' `
  -Game 'D:/Games/MyGame' -OutputDirectory 'D:/Evidence/publish-smoke'
```

`--scenario` implies a hidden window, virtual time and offline audio. It requires
`--captures` and `--report`; each scenario has a step/whole-run timeout and an
additional real-time watchdog. JSON steps support named/coordinate clicks,
keyboard chords, Unicode text commits, waits, dialogue advancement, assertions,
screenshots, slider drags and host save/load. See
[build/scenarios](build/scenarios) and the [format reference](docs/design/release.md).
Failed steps produce `failure.png`; remaining steps are reported as blocked.
`--translations` selects the root containing language subdirectories; `--lang`
selects one language. `--l10n-actions` retains the localization module's timed
language/font/reload/layout/menu JSON format. Scenario keyboard input goes through
the same overlay filter as interactive input, including F6–F10.

### Native-runtime verification kit

`lmplayer build-verify-kit` builds a user-operated verification game and matching
loose assets. `lmplayer verify-compare` compares saved observations and screenshots,
including explicit external-frame pairs. Generation requires a local runtime stub
and sample resources. The [verification guide](docs/verification/README.md) includes
the automatic suite, native capture runner, save-interoperability procedure, and
IME/DPI/audio checklist. Generated game resources are kept outside the repository.

## Build and test

Install .NET SDK **10.0.404** or a compatible later .NET 10 feature band, then run
these commands from the repository root:

```powershell
dotnet build
dotnet test
dotnet run --project src/LiveMaker.Cli -- help
dotnet run --project src/LiveMaker.Cli -- version
```

`global.json` selects the SDK and the native Microsoft.Testing.Platform test
runner. The tests use xUnit v3; no VSTest adapter is needed. NuGet versions are
centralized in `Directory.Packages.props`.

All projects target `net10.0`, enable nullable reference types and implicit
usings, and treat warnings as errors. Culture-sensitive API analyzer rules
CA1304, CA1305, CA1307, CA1309, CA1310, and CA1311 are errors during builds.
The CLI and Player use system globalization on macOS for Unicode filename normalization
and invariant globalization on Windows. The CLI uses UTF-8
console output; the GUI writes UTF-8 logs. CP932 support uses the framework's
`CodePagesEncodingProvider`.

## Solution layout

| Project | Responsibility |
| --- | --- |
| `src/LiveMaker.Core` | Archives, formats, expressions, VM, and localization |
| `src/LiveMaker.Media` | Device-independent text layout and audio mixing |
| `src/LiveMaker.Cli` | Headless tools; executable name `lmplayer` |
| `src/LiveMaker.Player` | Interactive player and rendering/audio backend |
| `tests/LiveMaker.Tests` | Unit tests and opt-in resource tests |
| `tests/fixtures` | Attributed synthetic fixtures from livenyan |

Engineering decisions are recorded in [docs/decisions.md](docs/decisions.md).
Non-obvious format/runtime semantics and their evidence belong in
[docs/compatibility.md](docs/compatibility.md).

## Adding a CLI command

Add one `ICliCommand` implementation with a public parameterless constructor under `src/LiveMaker.Cli/Commands/`.
The untrimmed CLI discovers it automatically; see [D004](docs/decisions.md#d004) for naming, argument ownership and exit codes.

## Test resources

Synthetic fixtures are copied to the test output directory. Use
`LiveMaker.Tests.TestSupport.TestResources.FixturePath("ゲームメイン.lsb")`
or `FixturePath("evt", "終了待ち.lsb")`; lookup does not depend on the working
directory. Provenance and regeneration information are in
[tests/fixtures/README.md](tests/fixtures/README.md).

Tests requiring external resources are opt-in:

| Environment variable | Directory contents | Helper property |
| --- | --- | --- |
| `LM_SAMPLE_GAME` | Original sample game, including `Game.exe` | `SampleGameDirectory` |
| `LM_OFFICIAL_DIR` | Extracted `adv-type1/` and `mes-control/` trees | `OfficialDirectory` |
| `LM_SAMPLE_EXTRACT` | VF archive extracted by pylivemaker | `SampleExtractDirectory` |
| `LM_DRILL_DIR` | Parent of the RJ146346, RJ102113 and RJ01230478 release folders | Optional split-VF and title-to-story regressions |

Call these `TestResources` properties inside a test body. If the variable is
unset or its directory is missing, the helper invokes xUnit v3's `Assert.Skip`
and the runner reports a skipped test. `RequireEnvironmentDirectory(name)` is
also available. A configured directory with missing expected content is a test
failure, so incorrect resource setups remain visible.

In the development workspace, resource preparation is reproducible with
`uv run --with pylivemaker tool/prepare_test_resources.py` from the workspace
root. Outputs and JSON extraction reports go under `tmp/`. The ADV-TYPE1 ZIP
retains its internal `ADV-TYPE1/` directory.

## License

This project is licensed under **GPL-3.0-or-later**: GNU General Public License
version 3, or (at your option) any later version. See [LICENSE](LICENSE).
Dependency versions and licenses are recorded in the engineering decisions.
Game assets and extracted official packages are external test data and are not
distributed in this repository.
