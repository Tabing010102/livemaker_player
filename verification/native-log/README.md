# Native LiveLog diagnostic

`LiveLog.c` implements the optional 32-bit runtime ABI: `LiveLogInit(PChar)` and
`LiveLogWrite(PChar)` receive the NUL-terminated CP932 pointer in EAX;
`LiveLogFinal()` has no arguments. All return values are unused. No Delphi string
prefix is read or modified. GCC `regparm(3), force_align_arg_pointer` preserves
callee-saved registers even with the runtime's stack alignment.

```powershell
./verification/native-log/Build-LiveLog.ps1 -Output "$ws/tmp/p6-kit4/native-log/LiveLog.dll"
./verification/native-log/Test-LiveLog.ps1 -Output "$ws/tmp/p6-kit4/logger-check"
```

Both accept `-Compiler` for another 32-bit MinGW GCC. The test builds and executes
only our own I386 harness: eight stack alignments, Delphi-style PChar storage,
CP932 bytes, normal/abrupt exit, a live hang followed by forced kill, and an invalid
requested path. It checks the default and both selectable flush modes (12 runs).

## Files and flush policy

- Append each line with synchronous `WriteFile` to the requested `dbglog.txt` and
  to `probe-livelog.txt` beside the executable. Files allow shared read/write/delete.
- No process-local stdio buffering. The completed tail is readable while hung and
  survives abrupt process termination through the OS cache; this is not a claim
  of power-loss durability between disk flushes.
- Default `FlushFileBuffers`: every 64 lines or on the next write after 250ms.
  Init and Final force a flush. `LM_LIVELOG_FLUSH=line` forces every line;
  `periodic` selects the default explicitly.
- Init records PID, ACP, requested-file error, working directory and flush policy.
  Final appends a marker. Optional `LM_PROBE_HOST_PID` retains the probe v1 process
  handle handoff (`probe-process.json`), duplicating only query/wait rights.

P6-KIT4 measurement replayed 2,061 real Player `audio-stress` command lines five
times through this DLL on this machine (the native game was never launched):

| Policy | ms / page replay | μs / line |
|---|---:|---:|
| Every line | 377.282 | 183.058 |
| 64 lines / 250ms | 19.331 | 9.379 |

The page advances 10,768 virtual ms. Periodic flush avoids ~358ms extra logging
per page while retaining completed command writes on process failure. Measurements
are harness overhead, not a native-runtime performance claim. `Benchmark.c` takes
a CP932 trace-lines file and optional replay count; results and source trace are
under `tmp/p6-kit4/log-benchmark-*` and `audio-stress-*`.

## Kit integration

`Prepare-Kit.ps1` builds the logger, passes `--native-log` to the builder and checks
every native `Verify.exe`. Main, cases, focus variants, official sources and sample
context receive a DLL and `command-map.json`. `native-command-map` reads an archive
without executing it. The map preserves **all** commands sharing a source line.

`Run-Session.ps1` copies both logs, the map and `last-command.json` to the run's
results. `analyze-feedback.py` reads that JSON or decodes a raw CP932 tail as a
fallback, for both the full guide and the five-case component probe format.
Native logging happens **before execution**: the last line can be a faulting
command or a suspended Wait, and does not prove success.
