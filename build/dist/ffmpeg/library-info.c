/* Build-time evidence from the installed shared libraries. Not part of the payload. */
#include <stdio.h>
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/avutil.h>
#include <libswresample/swresample.h>
#include <libswscale/swscale.h>

#define REPORT(lib) do { unsigned v = lib##_version(); \
    printf(#lib " %u.%u.%u\n  license: %s\n  configuration: %s\n", \
           v >> 16, (v >> 8) & 255, v & 255, lib##_license(), lib##_configuration()); } while (0)
int main(void) {
    printf("FFmpeg %s\n", av_version_info());
    REPORT(avutil); REPORT(swresample); REPORT(avcodec); REPORT(avformat); REPORT(swscale);
    return 0;
}
