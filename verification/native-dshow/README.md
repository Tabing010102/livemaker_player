# Independent I386 DirectShow diagnostic

This program runs Windows DirectShow filters, **not** LiveMaker or `live.dll`.
Build with the same MinGW32 GCC used for LiveLog/SmokeStub. Outputs stay under workspace `tmp/`.

```powershell
pwsh -NoProfile -File verification/native-dshow/Test-DirectShow.ps1 `
  -Output <workspace>/tmp/p6-native/dshow-new `
  -Media <workspace>/tmp/p6-native/media `
  -Ffmpeg <path-to-ffmpeg.exe>
uv run --no-project --with pylivemaker python verification/native-dshow/Summarize-DirectShow.py `
  <matrix-directory> <native-archive-Verify.exe> <summary.json>
```

- Original kit WMV, MPG, MPEG4-AVI and RGB-AVI are copied unchanged.
- Twenty-four variants: WMV1/WMV2 × silent/WMAv2 × GOP 1/50 × indexed file/nonseekable ASF pipe/index removed.
  Together with the four original controls, the default matrix is 28 inputs × 3 modes = 84 runs.
  The pipe emits plain ASF, not the `asf_stream` MMS transport wrapper. This FFmpeg still appends a Simple Index
  to pipe output (flags=3, broadcast+seekable, unpatched lengths). Do not equate nonseekable output with no index.
  `asf_index.py` removes the tail Simple Index from the eight indexed variants, updates File Properties length,
  and leaves encoded packets unchanged. The summary validates actual flags, index presence and the transformation.
  `-NoIndexOnly` runs just those eight additional controls, useful after an existing file/pipe matrix.
- `file`: FilterGraph + RenderFile; enumerate filter CLSIDs, connected pin types and all main HRESULTs;
  disable IVideoWindow AutoShow/Visible, mute audio, Run and wait up to 10 seconds for EC_COMPLETE.
- `async`: force the standard AsyncReader, AddFilter/Load, Render its output pin. This distinguishes source/splitter selection.
- `rgb24`: build with RenderFile, then insert a mandatory RGB24/FORMAT_VideoInfo SampleGrabber into the
  connected video path. Run/EC_COMPLETE plus a nonempty sample buffer proves that negotiation constraint works.
- Optional `-Modes asf`: explicitly create WM ASF Reader, AddFilter, IFileSourceFilter.Load and render its output pins.
  This mode only makes sense for ASF inputs; MPG/AVI controls may fail when forced through the ASF source.
  Run `DShowProbe INPUT OUTPUT.jsonl asf` in a directory containing INPUT to compare relative/absolute filenames.

Each process has a 20-second outer deadline, including graph construction/cleanup. JSONL flushes before and
after major calls so a hang retains its location. `Run=S_FALSE` is a successful asynchronous state transition;
EC_COMPLETE, exit zero and connected video are required. No-audio variants can legitimately lack an audio-volume interface.

The installed MinGW headers omit DirectShow interfaces. The small typed COM ABI declarations use vtable slots
from Windows SDK `strmif.h`/`control.h`; the build checks PE Machine=I386 and the program checks pointer size.
The program never registers filters or changes codec settings.

Read-only static investigation:

```powershell
uv run --no-project --with pefile --with capstone python verification/native-dshow/Inspect-LiveVideo.py `
  <tmp-copy-of-live.dll> <evidence-directory>
```

The inspector's addresses are specific to the sample DLL (SHA256
`19167dc6cef4f5175eea41bf28bcd7b9d91541dcba3eb4032dd82234baf443d8`, imagebase `0x10000000`).
It does not create an IDA session or execute/load the DLL.

Round 4 evidence: `tmp/p6-native/round4/directshow-final/` (60 file/pipe/control runs),
`directshow-noindex/` (24 index-free runs), plus explicit ASF and Locale Emulator controls.
See [the compatibility finding](../../docs/compatibility.md#comp-native-p6-r4) and [the archived investigation](../../docs/archive/docs/research/native-p6-round4.md) for native observations and scope.
