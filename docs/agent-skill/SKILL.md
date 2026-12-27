# LiveMaker Player Agent Skill

Use this skill when an Agent needs to inspect or drive a running LiveMaker Player. Prefer observation before input, use named scene targets when available, and keep screenshots small when they are only needed for visual confirmation.

## Start or find a Player

```powershell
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

Useful read-only commands are `status`, `scene`, `text`, `targets`, `vars`, `var-get`, `locks`, `history`, `slots`, `logs`, `screenshot` and `wait`. A wait can use `--text`, `--target`, `--ms`, `--timeout-ms`, `waitingForInput` or `idle` through the JSON interface.

## Input and state changes

```powershell
lmplayer ctl click --pid 1234 --target '回想'
lmplayer ctl advance --pid 1234
lmplayer ctl key --pid 1234 13
lmplayer ctl text-input --pid 1234 '旅人'
lmplayer ctl var-get --pid 1234 'global:HP'
lmplayer ctl var-set --pid 1234 'global:HP' 90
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

`lm_screenshot` returns an MCP `image` content block with `mimeType: image/png`. The HTTP endpoint is loopback-only at `http://127.0.0.1:<port>/mcp`, requires `Authorization: Bearer <token>`, and accepts only loopback Origin values. Keep the token from the instance record private.

## Recommended workflow

1. List instances and select a PID explicitly when more than one Player is running.
2. Read `status`, then `scene` to discover current text and targets.
3. Perform one named input action.
4. Use `wait` for the expected text, target or input state.
5. Re-read `status`/`scene` and inspect variables when the action changes state.
6. Capture a screenshot for visual checks and save it outside the repository.
7. Pause or enable read-only mode whenever a user needs to take over.

Do not call the operating system mouse API to control the game. Do not assume Japanese locale, a fixed window position or a fixed screen DPI. All input is dispatched through the Player scene and all VM changes occur at frame boundaries.
