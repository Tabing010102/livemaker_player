FFmpeg corresponding source for the LiveMakerPlayer Windows x64 distribution

ffmpeg-9.1.tar.xz is the unmodified official release (https://ffmpeg.org/).
Its detached upstream signature is included; the release-signing fingerprint
and all download SHA-256s are in lock.psd1. BUILD-COMMIT.txt in the source ZIP
identifies the exact LiveMaker build scripts, FFmpeg tag and w64devkit commit.

ffmpeg.exe and ffprobe.exe share six replaceable FFmpeg DLLs (LGPL-2.1-or-later).
No external media or hardware-acceleration library is linked. The Player uses
files and pipes, software decoding and raw RGBA / float PCM output. These are
not general-purpose network, capture or media-encoding builds. See the binary
ZIP's licenses/ffmpeg/build.txt for both tools' -version, -buildconf and -L.
The corresponding upstream MinGW-w64 and GCC sources and w64devkit's complete
build recipe/patches are included for the linked toolchain runtime code.
NASM and the compiler executables are build tools only.

Rebuild the distributed payload on Windows x64 with PowerShell 7.3+ and 7-Zip:
  1. Extract this ZIP. In PowerShell, cd to the directory containing this file.
  2. ./build-media.ps1 -CacheDirectory "$PWD" -WorkDirectory "$PWD/work"
     Use an unused work directory. The two pinned build-tool archives are
     downloaded if missing; they can also be preseeded here for offline use.
     HTTPS_PROXY (if needed) is honored. All inputs and outputs are checked.
  3. The resulting ffmpeg-9.1-win64-lgpl-shared/media directory can be used
     directly. The build itself is in work/ffmpeg-9.1; see work/build.log.

To modify or relink, extract ffmpeg-9.1.tar.xz to a fresh directory, edit its
sources, put the pinned w64devkit/bin and NASM directory on PATH, and run
  sh <path-to-configure-win64.sh>
from the source root. Copy the two EXEs and the six DLLs from installed/bin to
a directory of your choice; set LM_FFMPEG to that directory's ffmpeg.exe or
replace the application's entire media directory. Do not mix FFmpeg DLL ABIs.
The distribution hashes are packaging checks, not runtime restrictions.

Updating the pin: check https://ffmpeg.org/download.html for the latest numbered
release, verify the release tarball signature with the published key, review
LICENSE.md, configure's external library lists, imported DLLs and the in-tree
notices against compiler dependency files, then update lock.psd1 and rebuild.
