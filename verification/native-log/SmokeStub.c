/* Synthetic I386 recorder fixture. No LiveMaker code is linked or executed. */
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static HWND app, game;
static char mode[80];
static DWORD started;
static int child;
static void publish_process(void) {
    char receiver[32];HANDLE host,remote;FILE *f;
    if(!GetEnvironmentVariableA("LM_PROBE_HOST_PID",receiver,sizeof(receiver)))return;
    host=OpenProcess(PROCESS_DUP_HANDLE,FALSE,(DWORD)strtoul(receiver,NULL,10));if(!host)return;
    if(DuplicateHandle(GetCurrentProcess(),GetCurrentProcess(),host,&remote,SYNCHRONIZE|PROCESS_QUERY_LIMITED_INFORMATION,FALSE,0)){
        f=fopen("probe-process.json","wb");if(f){fprintf(f,"{\"receiverPid\":%lu,\"pid\":%lu,\"handle\":%lu}",strtoul(receiver,NULL,10),(unsigned long)GetCurrentProcessId(),(unsigned long)remote);fclose(f);}
    }
    CloseHandle(host);
}
static void line(int number) {
    FILE *f=fopen("dbglog.txt","ab");
    if(f){fprintf(f,"%08lX : stub.lsb(%d)\r\n",(unsigned long)(GetTickCount()-started),number);fflush(f);fclose(f);}
}
static void finish(int number) {
    FILE *f;line(number);f=fopen("dbglog.txt","ab");if(f){fputs("# LiveLogFinal\r\n",f);fclose(f);}
    DestroyWindow(game);DestroyWindow(app);
}
static LRESULT CALLBACK Proc(HWND w,UINT msg,WPARAM wp,LPARAM lp) {
    if(msg==WM_TIMER && !child){
        DWORD elapsed=GetTickCount()-started;
        if(!strcmp(mode,"busy")){line(1);return 0;}
        if(elapsed<1500)return 0;
        KillTimer(w,1);
        if(!strcmp(mode,"complete")){CopyFileA("fixture.dat","save.dat",FALSE);finish(2);}
        else if(!strcmp(mode,"stopped"))finish(1);
        else if(!strcmp(mode,"missing"))finish(2);
        else if(!strcmp(mode,"crash"))ExitProcess(0xcfffffff);
        else if(!strcmp(mode,"dialog"))MessageBoxW(game,L"Synthetic unexpected decoder failure",L"Smoke stand-in",MB_OK|MB_ICONERROR);
        return 0;
    }
    if(msg==WM_CLOSE){
        if(!strcmp(mode,"close")){
            if(MessageBoxW(game,L"Exit synthetic smoke?",L"Confirm",MB_YESNO)==IDYES){CopyFileA("fixture.dat","save.dat",FALSE);finish(2);}return 0;
        }
    }
    if(msg==WM_PAINT){PAINTSTRUCT ps;HDC dc=BeginPaint(w,&ps);HBRUSH b=CreateSolidBrush(RGB(30,130,90));FillRect(dc,&ps.rcPaint,b);DeleteObject(b);EndPaint(w,&ps);return 0;}
    if(msg==WM_DESTROY && w==app){PostQuitMessage(0);return 0;}
    return DefWindowProcW(w,msg,wp,lp);
}
int WINAPI WinMain(HINSTANCE instance,HINSTANCE previous,LPSTR command,int show) {
    WNDCLASSW wc;RECT rect={0,0,640,480};MSG msg;FILE *f;char path[MAX_PATH];
    (void)previous;(void)show;
    SetErrorMode(SEM_NOGPFAULTERRORBOX|SEM_FAILCRITICALERRORS);
    child=strstr(command,"child")!=NULL;
    GetPrivateProfileStringA("stub","mode","complete",mode,sizeof(mode),".\\mode.ini");
    started=GetTickCount();
    if(!child){f=fopen("stub-proof.txt","wb");if(f){fputs("SYNTHETIC I386 ONLY",f);fclose(f);}line(0);publish_process();if(!strcmp(mode,"fastcrash"))ExitProcess(0xcfffffff);}
    memset(&wc,0,sizeof(wc));wc.lpfnWndProc=Proc;wc.hInstance=instance;wc.lpszClassName=L"TApplication";RegisterClassW(&wc);
    app=CreateWindowW(wc.lpszClassName,L"Smoke fixture application",WS_VISIBLE,0,0,0,0,NULL,NULL,instance,NULL);
    wc.lpszClassName=L"SmokeStandIn";RegisterClassW(&wc);AdjustWindowRect(&rect,WS_OVERLAPPEDWINDOW,FALSE);
    game=CreateWindowW(wc.lpszClassName,L"Synthetic native smoke fixture",WS_OVERLAPPEDWINDOW|WS_VISIBLE,80,80,rect.right-rect.left,rect.bottom-rect.top,app,NULL,instance,NULL);
    if(!child){
        if(!strcmp(mode,"close")||!strcmp(mode,"wait"))line(3);
        SetTimer(game,1,100,NULL);
        if(!strcmp(mode,"tree")){
            STARTUPINFOA si;PROCESS_INFORMATION pi;char cmd[2*MAX_PATH];
            GetModuleFileNameA(NULL,path,sizeof(path));snprintf(cmd,sizeof(cmd),"\"%s\" child",path);
            memset(&si,0,sizeof(si));si.cb=sizeof(si);
            if(CreateProcessA(path,cmd,NULL,NULL,FALSE,0,NULL,NULL,&si,&pi)){CloseHandle(pi.hThread);CloseHandle(pi.hProcess);}
        }
    }
    while(GetMessageW(&msg,NULL,0,0)>0){TranslateMessage(&msg);DispatchMessageW(&msg);}
    return 0;
}
