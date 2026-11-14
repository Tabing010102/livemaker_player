#include <windows.h>
#include <stdio.h>
#include <string.h>
extern unsigned abi_call(FARPROC function,const char *argument,unsigned padding);
int main(int argc,char **argv) {
    HMODULE module=LoadLibraryA("LiveLog.dll"); FARPROC init,write,final; unsigned errors=0,i;
    struct {int refs,length;char text[64];} delphi={37,26,"00000001 : probe-main.lsb(0)"};
    if(!module)return 91;
    init=GetProcAddress(module,"LiveLogInit");write=GetProcAddress(module,"LiveLogWrite");final=GetProcAddress(module,"LiveLogFinal");
    if(!init || !write || !final)return 92;
    errors|=abi_call(init,argc>2 ? argv[2] : "requested.txt",0);
    for(i=0;i<8;i++)errors|=abi_call(write,delphi.text,i);
    errors|=abi_call(write,"00000002 : \x83\x6d\x83\x78\x83\x8b(1)",3);
    errors|=abi_call(write,"",1);errors|=abi_call(write,"LAST-LINE-BEFORE-EXIT",2);
    if(delphi.refs!=37 || delphi.length!=26 || strcmp(delphi.text,"00000001 : probe-main.lsb(0)"))errors|=16;
    printf("abiErrors=%u pointerBits=%u\n",errors,(unsigned)(sizeof(void*)*8));fflush(stdout);
    if(argc>1 && !strcmp(argv[1],"abrupt"))TerminateProcess(GetCurrentProcess(),errors ? 94 : 77);
    if(argc>1 && !strcmp(argv[1],"hang"))Sleep(INFINITE);
    errors|=abi_call(final,(const char*)0xdeadbeef,3);FreeLibrary(module);return errors ? 93 : 0;
}
