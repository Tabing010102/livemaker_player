# LiveMaker 3 Player

An open-source, cross-locale reimplementation of the LiveMaker 3 player in
C# / .NET 10. The project aims to read original CP932 resources, render Unicode
text without a Japanese system locale, and support VNTT JSON translation
catalogs and resource overrides.

**Status:** Phase 0 engineering baseline. The solution builds, the CLI provides
`help` and `version`, and the test infrastructure is ready. Game execution and
format commands will be implemented in later phases.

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
Both application entry points use invariant globalization and UTF-8 console
output. CP932 support uses the framework's `CodePagesEncodingProvider`.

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
