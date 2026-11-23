# LiveMaker 3 Player

An open-source, cross-locale reimplementation of the LiveMaker 3 player in
C# / .NET 10. The project aims to read original CP932 resources, render Unicode
text without a Japanese system locale, and support VNTT JSON translation
catalogs and resource overrides.

**Status:** working Windows x64 player, format/translation CLI, script VM,
original save import, Cinema/Motion, text/history and controls. Windows x64 release
packaging and bounded two-game scenario automation are available. Compatibility
findings and reproducible results are in [release.md](docs/design/release.md).

## Run and publish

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
or run `.\LiveMaker.Player.exe 'D:\Games\MyGame'`. Double-clicking the Player alone
shows drag-and-drop instructions. The [Chinese user guide](build/dist/readme.zh-CN.txt)
ships as `使用说明.txt`. Translation/inspection commands are in `tools/lmplayer.exe`.
Saves and the font cache live under `%LOCALAPPDATA%/LiveMakerPlayer/saves/<game-id>/`.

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
`%LOCALAPPDATA%/LiveMakerPlayer/logs/player.log`, or `--log FILE`.
For a live Windows debug console, press **F3** or pass `--debug-console`.
Type `help` for commands and shortcuts, `help font` for examples, or `vars` to inspect and edit VM variables.
`lang zh` / `lang en` switches console UI language without changing the game translation. Select the console level in the drop-down or with `level`;
`filelevel` and `raylevel` control file and native logging independently. [Command and shortcut reference / 调试控制台](docs/debug-console.md)
`lmplayer.exe help` lists the CLI's archive, image, script, trace and VNTT commands.
Game resources and the optional MIDI SoundFont are supplied separately.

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
work out of the box in the Windows ZIP: the Player runs the matching `ffmpeg`,
`ffprobe` and shared DLLs in `media/`. To override the bundle, set `LM_FFMPEG`
to your own executable with `ffprobe` alongside it (`LM_FFPROBE` overrides that path).
See [video.md](docs/design/video.md) for configuration and timing limits.
LivePixelFont `.lft` loading and rendering is available, with the remaining
real-sample validation boundary documented in [lft.md](docs/formats/lft.md).

F11 or Alt+Enter toggles borderless fullscreen. Ctrl+Plus/Minus changes the
window scale (50%, 75%, 100%, 150%, 200%). Escape belongs to the game's own UI.
**F4** cycles the title bar through frame statistics (including 1% low FPS), VM, .NET runtime, and back to the game title.
The interactive title shows the actual fitted framebuffer scale when it differs from 100%, then any non-default game speed, then the performance page.
Try `fps 30`, `vsync on`, `speed 2`, `perf 2` in F3; F4 measures real frames and VM ticks per wall second. Device audio and external movies keep their tempo.
Alt+F4 closes the window. [性能指标说明](docs/debug-console.md#f4性能标题)
F6 opens the localization panel; F7 cycles languages, **F8 opens the font picker** (click, or arrows + Enter; Esc cancels; Shift+F8 cycles), F9 reloads
translations, and F10 toggles layout bounds. F12 takes a raylib screenshot; `shot [file.png]` saves a PNG in the game's save directory under `screenshots/` by default.
The initial title comes from the project; logical coordinates and letterboxing
are preserved when resizing. Windows uses a PerMonitorV2 DPI manifest.

### Player options

Run `LiveMaker.Player.exe --help --log help.txt` for the complete registry.
The options below use milliseconds and zero-based save slots/menu indices.

| Purpose | Options |
| --- | --- |
| Game resources | `--encoding cp932`, `--lang LANG`, `--translations DIR`, `--font NAME`, `--soundfont FILE`, `--midi-bank auto\|system\|none\|FILE`, `--no-audio` |
| Saves | `--save-dir DIR`, `--load-slot N` (keep saves outside the game directory) |
| Window | `--fullscreen`, `--scale 0.5\|0.75\|1\|1.5\|2`, `--width N`, `--height N`, `--inactive project\|pause\|continue` |
| Bounded execution | `--timeout-ms N` (interactive play: unlimited; automation: 60000 ms unless the scenario sets its own limit; 0 disables the option), `--wall-timeout-ms N`, `--max-frames N` |
| Automation | `--hidden`, `--virtual-time`, `--frame-ms N`, `--auto-click`, `--click-interval-ms N`, `--auto-click-after-ms N` |
| Captures | `--captures DIR`, `--capture-at-ms N,N,...`, `--stop-after-pages N`, `--screenshot-ms N` |
| Scenario/report | `--scenario FILE`, `--l10n-actions FILE.json`, `--report FILE`, `--coverage`, `--log FILE` |
| Debug and logging | `--debug-console`, `--console-lang zh\|en` (default: system UI), `--log-level` (default info), `--file-log-level` (default trace; `LM_FILE_LOG_LEVEL`), `--raylib-log-level` (default info; `LM_RAYLIB_LOG_LEVEL`). All three accept `trace/debug/info/warn/error`. |
| Performance | `--perf-title off\|1\|2\|3` (interactive only), `--perf-log FILE.jsonl`, `--perf-interval-ms N` (default 5000), `--font-cache DIR` |
| Cache budgets (MiB) | `--image-cache-mb 256`, `--texture-cache-mb 256`, `--audio-cache-mb 128`, `--font-atlas-mb 32` |

Legacy spellings remain supported: `--exit-ms`, `--frames`, `--click-ms`,
`--capture-dir`, `--capture-times`, `--exit-after-pages`. `--screenshot-ms`
captures once then exits unless a page limit was also requested. Normal automated
captures include `title.png` and `page-NNN.png`; scenarios capture explicit steps.
Without `--captures` or a page limit, ordinary play skips automatic page GPU readbacks.
Cache budgets target an 8 GB machine; scene images and loaded audio voices remain pinned,
so the active working set may exceed a budget. Zero retains only active image/audio entries.
Font atlases recycle between frames; the last rebuild frame's glyph set provides a minimum
working-set allowance to prevent repeated rebuilding of a large page.
The persistent font index defaults to `save-dir/cache/fonts-v1.json` and validates file
size/timestamps on startup. See [performance.md](docs/design/performance.md) for accounting,
measurements, progressive PCM/underrun accounting and the bounded soak runner.

```powershell
LiveMaker.Player.exe 'D:/Games/MyGame/Game.exe' --hidden --auto-click `
  --timeout-ms 900000 --wall-timeout-ms 930000 --save-dir 'D:/Evidence/saves' `
  --soundfont 'D:/Fonts/GeneralUser-GS.sf2' --perf-log 'D:/Evidence/perf.jsonl' `
  --log 'D:/Evidence/player.log'
uv run build/perf-summary.py 'D:/Evidence/perf.jsonl'
```

The summary emits `.summary.json` and `.svg` next to each log. Frame percentiles are
per sampling interval (including frame pacing); the run summary labels interval medians explicitly.
The final report retains the most recent 1024 selections and a total `selectionCount`.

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
Both application entry points use invariant globalization. The CLI uses UTF-8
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

Add a single file under `src/LiveMaker.Cli/Commands/`. Implement `ICliCommand`
with a concrete class and a public parameterless constructor. For example:

```csharp
namespace LiveMaker.Cli.Commands;

public sealed class ExampleCommand : ICliCommand
{
    public string Name => "example";
    public string Description => "Describe the command here.";
    public string Usage => "lmplayer example [arguments]";

    public int Execute(CommandContext context, string[] arguments)
    {
        context.Output.WriteLine("日本語 / 中文");
        return 0;
    }
}
```

The CLI discovers commands in its own assembly by reflection. SDK file globs
include the source automatically, and `help` lists the new command. No shared
registry, project file, or entry-point edit is required. Command names must be
unique and are compared ordinally. Constructors should be side-effect-free.
`arguments` excludes the command name; each command parses its own arguments.
Use `context.Output` for output and `context.Error` for diagnostics. Return `0`
for success, `1` for operational failure, and `2` for invalid command usage.

Supported help/version aliases are `-h`, `--help`, `-v`, and `--version`.
`lmplayer help <command>` and `lmplayer <command> --help` display command help.
The reflection-based catalog assumes untrimmed assemblies; a source-generated
catalog can replace discovery when Native AOT is introduced.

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
