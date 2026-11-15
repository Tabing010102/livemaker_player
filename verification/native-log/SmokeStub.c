/* Synthetic I386 recorder fixture. No LiveMaker code is linked or executed. */
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static HWND app, game;
static char mode[80];
static DWORD started;
static int child;
static HANDLE log_file=INVALID_HANDLE_VALUE;
static int partial_stage;
static void publish_process(void) {
    char receiver[32];HANDLE host,remote;FILE *f;
    if(!GetEnvironmentVariableA("LM_PROBE_HOST_PID",receiver,sizeof(receiver)))return;
    host=OpenProcess(PROCESS_DUP_HANDLE,FALSE,(DWORD)strtoul(receiver,NULL,10));if(!host)return;
    if(DuplicateHandle(GetCurrentProcess(),GetCurrentProcess(),host,&remote,SYNCHRONIZE|PROCESS_QUERY_LIMITED_INFORMATION,FALSE,0)){
        f=fopen("probe-process.json","wb");if(f){fprintf(f,"{\"receiverPid\":%lu,\"pid\":%lu,\"handle\":%lu}",strtoul(receiver,NULL,10),(unsigned long)GetCurrentProcessId(),(unsigned long)remote);fclose(f);}
    }
    CloseHandle(host);
}
static void append(const char *text) {
    DWORD written;
    if(log_file!=INVALID_HANDLE_VALUE)WriteFile(log_file,text,(DWORD)strlen(text),&written,NULL);
}
static void page_line(const char *page,int number) {
    char text[256];
    snprintf(text,sizeof(text),"%08lX : %s(%d)\r\n",(unsigned long)(GetTickCount()-started),page,number);
    append(text);
}
static void line(int number) { page_line("stub.lsb",number); }
static void finish(int number) {
    line(number);append("# LiveLogFinal\r\n");
    DestroyWindow(game);DestroyWindow(app);
}
static LRESULT CALLBACK Proc(HWND w,UINT msg,WPARAM wp,LPARAM lp) {
    if(msg==WM_TIMER && !child){
        DWORD elapsed=GetTickCount()-started;
        if(!strcmp(mode,"limit-busy")){line(6);return 0;}
        if(!strncmp(mode,"title",5)){
            /* An early menu visit is followed by a white transition on another page. */
            if(elapsed<2500)page_line("wrong.lsb",0);
            else{
                if(strcmp(mode,"title-once"))line(5);
                page_line("idle.lsb",0);InvalidateRect(game,NULL,FALSE);
            }
            return 0;
        }
        if(!strcmp(mode,"busy")){line(1);return 0;}
        if(!strncmp(mode,"poll",4)){
            if(strcmp(mode,"pollonce") && strcmp(mode,"pollburst"))line(4);
            page_line(!strcmp(mode,"pollwrong") || (!strcmp(mode,"pollreset") && elapsed<1500) ? "wrong.lsb" : "idle.lsb",0);
            return 0;
        }
        if(!strcmp(mode,"partial")){
            if(elapsed>=500 && !partial_stage){append("00000020 : stub.lsb(");partial_stage=1;}
            if(elapsed>=1100 && partial_stage==1){append("3)\r\n");partial_stage=2;}
            return 0;
        }
        if(!strcmp(mode,"actions") && elapsed<7200)return 0;
        /* Leave room for the recorder's cold Win32/JIT path to obtain a real capture. */
        if(!strcmp(mode,"complete") && elapsed<4000)return 0;
        if(elapsed<1500)return 0;
        KillTimer(w,1);
        if(!strcmp(mode,"complete")||!strcmp(mode,"actions")){CopyFileA("fixture.dat","save.dat",FALSE);finish(2);}
        else if(!strcmp(mode,"tail")){CopyFileA("fixture.dat","save.dat",FALSE);append("000005DD : stub.lsb(2)");ExitProcess(0);}
        else if(!strcmp(mode,"stopped"))finish(1);
        else if(!strcmp(mode,"missing"))finish(2);
        else if(!strcmp(mode,"crash"))ExitProcess(0xcfffffff);
        else if(!strcmp(mode,"limit-crash"))ExitProcess(0xcfffffff);
        else if(!strcmp(mode,"limit-exit"))finish(6);
        else if(!strcmp(mode,"limit-dialog"))MessageBoxW(game,L"Unexpected WMV diagnostic error",L"Smoke stand-in",MB_OK|MB_ICONERROR);
        else if(!strcmp(mode,"dialog"))MessageBoxW(game,L"Synthetic unexpected decoder failure",L"Smoke stand-in",MB_OK|MB_ICONERROR);
        return 0;
    }
    if(msg==WM_CLOSE){
        if(!strncmp(mode,"title",5)){CopyFileA("fixture.dat","save.dat",FALSE);finish(2);return 0;}
        if(!strcmp(mode,"close")){
            if(MessageBoxW(game,L"Exit synthetic smoke?",L"Confirm",MB_YESNO)==IDYES){CopyFileA("fixture.dat","save.dat",FALSE);finish(2);}return 0;
        }
    }
    if(msg==WM_PAINT){
        PAINTSTRUCT ps;HDC dc=BeginPaint(w,&ps);
        int white=!strcmp(mode,"title-white")||(!strncmp(mode,"title",5)&&GetTickCount()-started<2500);
        HBRUSH b=CreateSolidBrush(white ? RGB(255,255,255) : RGB(30,130,90));
        FillRect(dc,&ps.rcPaint,b);DeleteObject(b);EndPaint(w,&ps);return 0;
    }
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
    if(!child){
        /* Match LiveLog: one append-only handle remains open for the entire process. */
        log_file=CreateFileA("dbglog.txt",FILE_APPEND_DATA,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,NULL,OPEN_ALWAYS,FILE_ATTRIBUTE_NORMAL,NULL);
        if(log_file==INVALID_HANDLE_VALUE)return 2;
        f=fopen("stub-proof.txt","wb");if(f){fputs("SYNTHETIC I386 ONLY; FILE_APPEND_DATA; SHARE_RW_DELETE; HELD_UNTIL_EXIT",f);fclose(f);}
        line(0);publish_process();if(!strcmp(mode,"fastcrash"))ExitProcess(0xcfffffff);
    }
    memset(&wc,0,sizeof(wc));wc.lpfnWndProc=Proc;wc.hInstance=instance;wc.lpszClassName=L"TApplication";RegisterClassW(&wc);
    app=CreateWindowW(wc.lpszClassName,L"Smoke fixture application",WS_VISIBLE,0,0,0,0,NULL,NULL,instance,NULL);
    wc.lpszClassName=L"SmokeStandIn";RegisterClassW(&wc);AdjustWindowRect(&rect,WS_OVERLAPPEDWINDOW,FALSE);
    game=CreateWindowW(wc.lpszClassName,L"Synthetic native smoke fixture",WS_OVERLAPPEDWINDOW|WS_VISIBLE,80,80,rect.right-rect.left,rect.bottom-rect.top,app,NULL,instance,NULL);
    if(!child){
        if(!strcmp(mode,"close")||!strcmp(mode,"wait")||!strcmp(mode,"actions"))line(3);
        if(!strncmp(mode,"title",5))line(5);
        if(!strncmp(mode,"limit",5))line(6);
        if(!strcmp(mode,"pollonce"))line(4);
        if(!strcmp(mode,"pollburst")){line(4);line(4);line(4);}
        SetTimer(game,1,100,NULL);
        if(!strcmp(mode,"tree")){
            STARTUPINFOA si;PROCESS_INFORMATION pi;char cmd[2*MAX_PATH];
            GetModuleFileNameA(NULL,path,sizeof(path));snprintf(cmd,sizeof(cmd),"\"%s\" child",path);
            memset(&si,0,sizeof(si));si.cb=sizeof(si);
            if(CreateProcessA(path,cmd,NULL,NULL,FALSE,0,NULL,NULL,&si,&pi)){CloseHandle(pi.hThread);CloseHandle(pi.hProcess);}
        }
    }
    while(GetMessageW(&msg,NULL,0,0)>0){TranslateMessage(&msg);DispatchMessageW(&msg);}
    if(log_file!=INVALID_HANDLE_VALUE)CloseHandle(log_file);
    return 0;
}
