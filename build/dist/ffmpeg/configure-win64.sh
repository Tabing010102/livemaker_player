#!/bin/sh
# Run in the unmodified release tarball with w64devkit and NASM on PATH.
set -eu
unset CC CXX CPPFLAGS CFLAGS CXXFLAGS LDFLAGS MAKEFLAGS
export LC_ALL=C SOURCE_DATE_EPOCH=1789951930 TMPDIR=.
sh ./configure --prefix=./installed --arch=x86_64 --target-os=mingw32 \
    --disable-autodetect --disable-gpl --disable-nonfree --disable-version3 \
    --enable-shared --disable-static --disable-debug --disable-doc \
    --disable-programs --disable-avdevice --disable-avfilter --disable-hwaccels --disable-pthreads \
    --enable-w32threads --disable-network --disable-protocols --disable-encoders --disable-muxers \
    --extra-ldflags=-Wl,--no-insert-timestamp
# configure can silently ignore or disable components. Check the game/test formats.
for component in AVI_DEMUXER ASF_DEMUXER MP3_DEMUXER MPEGPS_DEMUXER MPEG1VIDEO_DECODER MPEG2VIDEO_DECODER \
        MP2_DECODER MPEG4_DECODER WMV2_DECODER WMAV2_DECODER MP3FLOAT_DECODER; do
    grep -Fqx "#define CONFIG_$component 1" config_components.h || { echo "Missing $component" >&2; exit 1; }
done
if grep -E '^#define CONFIG_.*_(ENCODER|MUXER|PROTOCOL|HWACCEL) 1$' config_components.h; then exit 1; fi
# Ordinary Windows accounts cannot create the unversioned Unix-style symlinks.
make -s V=1 'LN_S=cp -f' -j"${1:-4}"
make -s V=1 'LN_S=cp -f' install
