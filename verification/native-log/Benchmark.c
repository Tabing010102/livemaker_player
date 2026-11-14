/* Replay real Player command trace lines through our DLL, never the original runtime. */
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
typedef void (__attribute__((regparm(3))) *Log1)(const char*);
typedef void (__attribute__((regparm(3))) *Log0)(void);
int main(int argc,char **argv) {
    FILE *file;char buffer[8192],**lines=NULL;unsigned count=0,capacity=0,i,j,repeats=1;
    HMODULE dll;Log1 init,write;Log0 final;LARGE_INTEGER frequency,begin,end;double ms;
    if(argc<2)return 1;
    file=fopen(argv[1],"rb");if(!file)return 2;
    while(fgets(buffer,sizeof(buffer),file)){
        size_t n=strcspn(buffer,"\r\n");buffer[n]=0;
        if(count==capacity){capacity=capacity ? capacity*2 : 1024;lines=(char**)realloc(lines,capacity*sizeof(char*));if(!lines)return 3;}
        lines[count]=(char*)malloc(n+1);if(!lines[count])return 3;memcpy(lines[count++],buffer,n+1);
    }
    fclose(file);if(argc>2)repeats=(unsigned)strtoul(argv[2],NULL,10);
    dll=LoadLibraryA("LiveLog.dll");if(!dll)return 4;
    init=(Log1)GetProcAddress(dll,"LiveLogInit");write=(Log1)GetProcAddress(dll,"LiveLogWrite");final=(Log0)GetProcAddress(dll,"LiveLogFinal");
    if(!init || !write || !final)return 5;
    QueryPerformanceFrequency(&frequency);init("dbglog.txt");QueryPerformanceCounter(&begin);
    for(j=0;j<repeats;j++)for(i=0;i<count;i++)write(lines[i]);
    final();QueryPerformanceCounter(&end);ms=(end.QuadPart-begin.QuadPart)*1000.0/frequency.QuadPart;
    printf("{\"linesPerReplay\":%u,\"repeats\":%u,\"totalMs\":%.6f,\"msPerReplay\":%.6f,\"usPerLine\":%.6f}\n",count,repeats,ms,ms/repeats,ms*1000/(count*repeats));
    FreeLibrary(dll);for(i=0;i<count;i++)free(lines[i]);free(lines);return 0;
}
