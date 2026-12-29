# LiveMaker Player Agent Skill

Use this skill when an Agent needs to inspect or drive a running LiveMaker Player. Prefer observation before input, use named scene targets when available, and keep screenshots small when they are only needed for visual confirmation.

## Start or find a Player

Global options may appear before or after the subcommand. These forms are equivalent:

```powershell
lmplayer ctl --pid 1234 --json status
lmplayer ctl status --pid 1234 --json
lmplayer ctl list --json
lmplayer ctl launch 'D:\Games\MyGame\Game.exe' --hidden --mcp --mcp-http --json
```

The Player writes an instance record to `data/run/instance-<pid>.json`. Records contain the endpoint, an authentication token, feature flags and the HTTP MCP URL. Stale records are removed when `ctl list` reads them.

Interactive Player sessions enable local CLI control by default. Hidden, scenario and automation sessions keep all Agent endpoints off by default. Use `--control`, `LM_CONTROL=1`, `--mcp` or the F3 Agent Control window to opt in.

## Safe observation loop

```powershell
lmplayer ctl status --pid 1234 --json
lmplayer ctl scene --pid 1234 --json
lmplayer ctl vars --pid 1234 --limit 100 --json
lmplayer ctl screenshot --pid 1234 --json > frame.json
```

`scene` returns visible text and hit targets. Targets include a component name, type, menu index, enabled state and logical bounds. Use a target name for `click`, `move` and `drag` when possible; coordinate input uses logical scene coordinates.

Useful read-only commands are `status`, `scene`, `text`, `targets`, `vars`, `var-get`, `locks`, `history`, `slots`, `logs`, `screenshot` and `wait`. Human-readable output is the default; add `--json` for stable machine output. A screenshot summary never prints base64 unless `--json` is used; `--path FILE` saves a PNG.

Variable addresses accept `global:NAME`, `status:NAME` (persistent variables), `local:DEPTH:NAME`, `auto:DEPTH:NAME`, `system:NAME` or `@NAME`, `frame:DEPTH:NAME`, and `table:NAME`. Append `[i]` for an array element or `[row,column]` for a table cell. `vars` supports `--search`, `--category|--scope` (`global`, `status`/`persistent`, `local`, `auto`, `system`, `frame`, `table`, `locked`, `recent`), `--type`, `--match name|value|both`, `--parent`, `--offset`, and `--limit` (1–500). `var-get` reads scalars, array/table cells, and paged children of an array/table root. `var-set`, `var-lock`, `var-unlock ADDRESS|all`, and `locks` share the same address grammar.

## Input and state changes

```powershell
lmplayer ctl click --pid 1234 --target '回想'
lmplayer ctl advance --pid 1234
lmplayer ctl key --pid 1234 ENTER
lmplayer ctl key --pid 1234 CTRL+S
lmplayer ctl text-input --pid 1234 '旅人'
lmplayer ctl var-get --pid 1234 'global:HP'
lmplayer ctl var-set --pid 1234 'global:HP' --value 90
lmplayer ctl var-lock --pid 1234 'status:ClearFlag'
lmplayer ctl var-unlock --pid 1234 all
lmplayer ctl vars --scope persistent --match value --search '>100' --offset 5 --limit 20
lmplayer ctl pause --pid 1234
lmplayer ctl step --pid 1234 --frames 1
lmplayer ctl resume --pid 1234
```

Check the result of every mutating request. Read-only mode rejects input, variable writes, console commands and snapshot changes with `read_only`. The user-controlled pause button rejects mutating requests with `paused`; `status`, `scene`, variable reads, logs and screenshots remain available. `quit` is an explicit control request and should be used when an automation run owns the Player process.

## MCP

Start the stdio bridge with:

```powershell
lmplayer mcp --pid 1234
```

The bridge and the local HTTP endpoint expose the same ten tools:

`lm_instances`, `lm_launch`, `lm_observe`, `lm_screenshot`, `lm_input`, `lm_wait`, `lm_flow`, `lm_vars`, `lm_snapshot`, `lm_command`.

`lm_observe` accepts `status`, `scene`, `targets`, `text`, `vars`, `locks`, `history`, `slots`, and `logs`; `vars` delegates to `vars_find`. `lm_vars` accepts `find`/`vars_find`, `get`/`vars_get`, `set`/`var_set`, `lock`/`var_lock`, `unlock`/`var_unlock`, and `locks`/`vars_locks`. `lm_flow` accepts `status`, `pause`, `resume`, `step`, and `quit`; `lm_input` accepts `click`, `move`, `drag`, `key`, `text`, and `advance`; `lm_snapshot` accepts `list`, `save`, `restore`, and `delete`. Named keys include `ENTER`, `SPACE`, `ESC`, `TAB`, `UP`, `DOWN`, `LEFT`, `RIGHT`, `CTRL+S`, and single letters; integer Raylib codes and numeric strings are also accepted.

`lm_screenshot` returns an MCP `image` content block with `mimeType: image/png` and a short text block containing dimensions and an optional saved path. The HTTP endpoint is loopback-only at `http://127.0.0.1:<port>/mcp`, requires `Authorization: Bearer <token>`, and accepts only loopback Origin values. Keep the token from the instance record private.

## Recommended workflow

1. List instances and select a PID explicitly when more than one Player is running.
2. Read `status`, then `scene` to discover current text and targets.
3. Perform one named input action.
4. Use `wait` for the expected text, target or input state.
5. Re-read `status`/`scene` and inspect variables when the action changes state.
6. Capture a screenshot for visual checks and save it outside the repository.
7. Pause or enable read-only mode whenever a user needs to take over.

Do not call the operating system mouse API to control the game. Do not assume Japanese locale, a fixed window position or a fixed screen DPI. All input is dispatched through the Player scene and all VM changes occur at frame boundaries.
