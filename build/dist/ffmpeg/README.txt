FFmpeg corresponding source for the LiveMakerPlayer Windows x64 distribution

ffmpeg-8.1.3.tar.xz is the unmodified official release (https://ffmpeg.org/).
Its detached upstream signature is included; the release-signing fingerprint
and all download SHA-256s are in lock.psd1. BUILD-COMMIT.txt in the source ZIP
identifies the exact LiveMaker build scripts, FFmpeg tag and w64devkit commit.

The Player loads five replaceable FFmpeg DLLs (LGPL-2.1-or-later) in-process
via FFmpeg.AutoGen 8.1.0 (MIT). AVIO reads game bytes from memory; software
decoders produce RGBA and float PCM. Programs, avdevice, avfilter, hardware
acceleration, external libraries, protocols, muxers and encoders are disabled.
licenses/ffmpeg/build.txt records each DLL's runtime version, configuration
and license, queried by the build-time library-info.c probe.
The corresponding upstream MinGW-w64 and GCC sources and w64devkit's complete
build recipe/patches are included for the linked toolchain runtime code.
NASM and the compiler executables are build tools only.

Rebuild the distributed payload on Windows x64 with PowerShell 7.3+ and 7-Zip:
  1. Extract this ZIP. In PowerShell, cd to the directory containing this file.
  2. ./build-media.ps1 -CacheDirectory "$PWD" -WorkDirectory "$PWD/work"
     Use an unused work directory. The two pinned build-tool archives are
     downloaded if missing; they can also be preseeded here for offline use.
     HTTPS_PROXY (if needed) is honored. All inputs and outputs are checked.
   3. The resulting ffmpeg-8.1.3-win64-lgpl-shared/media directory can be used
      directly. The build itself is in work/ffmpeg-8.1.3; see work/build.log.

To modify or relink, extract ffmpeg-8.1.3.tar.xz to a fresh directory, edit its
sources, put the pinned w64devkit/bin and NASM directory on PATH, and run
  sh <path-to-configure-win64.sh>
from the source root. Copy the five DLLs from installed/bin to a directory of
your choice; set LM_FFMPEG_DIR to it or replace the application's entire media
directory and restart. Use the same library majors, with minors at least those
of FFmpeg.AutoGen 8.1.0. The Player never searches PATH for a media backend.
The distribution hashes are packaging checks, not runtime restrictions.

Updating the pin: check https://ffmpeg.org/download.html for an 8.1-series
release, verify the release tarball signature with the published key, review
LICENSE.md, configure's external library lists, imported DLLs and the in-tree
notices against compiler dependency files, then update lock.psd1 and rebuild.
