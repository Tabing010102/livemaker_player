**Status:** working Windows x64 player, format/translation CLI, script VM,
original save import, Cinema/Motion, text/history and controls. Windows x64 release
packaging and bounded two-game scenario automation are available. Compatibility
findings and reproducible results are in [release.md](docs/design/release.md).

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
