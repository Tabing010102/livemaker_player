#!/bin/sh
# Run in the unmodified release tarball with w64devkit and NASM on PATH.
set -eu
unset CC CXX CPPFLAGS CFLAGS CXXFLAGS LDFLAGS MAKEFLAGS
export LC_ALL=C SOURCE_DATE_EPOCH=1795133900 TMPDIR=.
sh ./configure --prefix=./installed --arch=x86_64 --target-os=mingw32 \
    --disable-autodetect --disable-gpl --disable-nonfree --disable-version3 \
    --enable-shared --disable-static --disable-debug --disable-doc \
    --disable-ffplay --disable-avdevice --disable-hwaccels --disable-pthreads \
    --enable-w32threads --disable-network --disable-protocols --enable-protocol=file,pipe \
    --disable-encoders --enable-encoder=rawvideo,pcm_f32le \
    --disable-muxers --enable-muxer=rawvideo,pcm_f32le \
    --disable-filters --enable-filter=fps,scale,aresample,pan,apad \
    --extra-ldflags=-Wl,--no-insert-timestamp
# configure can silently ignore an unknown component (the CLI format "f32le"
# is named "pcm_f32le" here). Check what the Player actually needs to run.
for component in RAWVIDEO_MUXER PCM_F32LE_MUXER RAWVIDEO_ENCODER PCM_F32LE_ENCODER \
        FPS_FILTER SCALE_FILTER PAN_FILTER APAD_FILTER ARESAMPLE_FILTER FILE_PROTOCOL PIPE_PROTOCOL \
        AVI_DEMUXER ASF_DEMUXER MP3_DEMUXER MPEG4_DECODER WMV2_DECODER WMAV2_DECODER MP3FLOAT_DECODER; do
    grep -Fqx "#define CONFIG_$component 1" config_components.h || { echo "Missing $component" >&2; exit 1; }
done
# Ordinary Windows accounts cannot create the unversioned Unix-style symlinks.
make -s V=1 'LN_S=cp -f' -j"${1:-4}"
make -s V=1 'LN_S=cp -f' install
