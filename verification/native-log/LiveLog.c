/* Native optional diagnostic ABI, verified at CFD8A/CFDFE, 18B82A and D1046.
   Delphi register: const PChar in EAX, no stack parameters, no used return value.
   Build with 32-bit MinGW. Never operate on a Delphi AnsiString prefix or heap. */
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>

#define EXPORT __declspec(dllexport) __attribute__((regparm(3),force_align_arg_pointer))
static HANDLE requested = INVALID_HANDLE_VALUE, fixed = INVALID_HANDLE_VALUE;
static CRITICAL_SECTION gate;
/* WriteFile is synchronous (no process-local stdio buffer). Batch disk flushes;
   a game crash still leaves its last completed line in the OS file cache. */
static int initialized, every_line;
static DWORD pending, last_flush;

static void append(HANDLE file, const char *data, DWORD length) {
    DWORD done;
    if (file == INVALID_HANDLE_VALUE) return;
    while (length) {
        if (!WriteFile(file, data, length, &done, NULL) || !done) break;
        data += done; length -= done;
    }
}
static void flush(void) {
    if (requested != INVALID_HANDLE_VALUE) FlushFileBuffers(requested);
    if (fixed != INVALID_HANDLE_VALUE) FlushFileBuffers(fixed);
    pending = 0; last_flush = GetTickCount();
}
static void line(const char *text) {
    const char *start = text ? text : "", *p = start;
    for (;;) {
        if (*p == '\r' || *p == '\n' || !*p) {
            append(requested, start, (DWORD)(p-start)); append(requested, "\r\n", 2);
            append(fixed, start, (DWORD)(p-start)); append(fixed, "\r\n", 2);
            if (every_line || ++pending >= 64 || GetTickCount()-last_flush >= 250) flush();
            if (!*p) break;
            if (*p == '\r' && p[1] == '\n') ++p;
            start = ++p; if (!*p) break;
        } else ++p;
    }
}
/* LEProc owns the original process handle. Duplicate only query/wait rights into
   our recorder so a Terminate-only page can still be timed after process exit. */
static void publish_process(wchar_t *beside) {
    char receiver[32], json[180]; HANDLE host, remote, file; DWORD n;
    wchar_t *slash; unsigned long pid;
    if (!GetEnvironmentVariableA("LM_PROBE_HOST_PID",receiver,sizeof(receiver))) return;
    pid=strtoul(receiver,NULL,10); if (!pid) return;
    host=OpenProcess(PROCESS_DUP_HANDLE,FALSE,pid); if (!host) return;
    if (DuplicateHandle(GetCurrentProcess(),GetCurrentProcess(),host,&remote,
        SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION,FALSE,0)) {
        slash=wcsrchr(beside,L'\\'); if (slash) wcscpy(slash+1,L"probe-process.json"); else wcscpy(beside,L"probe-process.json");
        file=CreateFileW(beside,GENERIC_WRITE,FILE_SHARE_READ,NULL,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,NULL);
        if (file!=INVALID_HANDLE_VALUE) {
            int size=snprintf(json,sizeof(json),"{\"receiverPid\":%lu,\"pid\":%lu,\"handle\":%lu}\r\n",pid,GetCurrentProcessId(),(unsigned long)remote);
            WriteFile(file,json,(DWORD)size,&n,NULL); FlushFileBuffers(file); CloseHandle(file);
        } else {
            HANDLE cleanup;
            if (DuplicateHandle(host,remote,GetCurrentProcess(),&cleanup,0,FALSE,DUPLICATE_SAME_ACCESS | DUPLICATE_CLOSE_SOURCE)) CloseHandle(cleanup);
        }
    }
    CloseHandle(host);
}
EXPORT void LiveLogInit(const char *path) {
    wchar_t beside[32768], *slash;
    char header[200], cwd[32768], policy[32]; DWORD error;
    if (initialized) return;
    InitializeCriticalSection(&gate); initialized = 1;
    every_line=0;
    if (GetEnvironmentVariableA("LM_LIVELOG_FLUSH",policy,sizeof(policy))) every_line = strcmp(policy,"periodic") != 0;
    GetModuleFileNameW(NULL,beside,32750); slash=wcsrchr(beside,L'\\');
    if (slash) wcscpy(slash+1,L"probe-livelog.txt"); else wcscpy(beside,L"probe-livelog.txt");
    fixed=CreateFileW(beside,FILE_APPEND_DATA,FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,NULL,OPEN_ALWAYS,FILE_ATTRIBUTE_NORMAL,NULL);
    requested=CreateFileA(path && *path ? path : "dbglog.txt",FILE_APPEND_DATA,FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        NULL,OPEN_ALWAYS,FILE_ATTRIBUTE_NORMAL,NULL);
    error=requested==INVALID_HANDLE_VALUE ? GetLastError() : 0;
    snprintf(header,sizeof(header),"# LiveLogInit pid=%lu requestedOpenError=%lu ACP=%u flush=%s",GetCurrentProcessId(),error,GetACP(),every_line ? "line" : "64-lines-or-250ms");
    line(header); line(path ? path : "<null path>");
    if (GetCurrentDirectoryA(sizeof(cwd),cwd)) {line("# working directory");line(cwd);}
    flush(); publish_process(beside);
}
EXPORT void LiveLogWrite(const char *text) {
    if (!initialized) return;
    EnterCriticalSection(&gate); line(text); LeaveCriticalSection(&gate);
}
EXPORT void LiveLogFinal(void) {
    if (!initialized) return;
    EnterCriticalSection(&gate); line("# LiveLogFinal"); flush();
    if (requested!=INVALID_HANDLE_VALUE) CloseHandle(requested);
    if (fixed!=INVALID_HANDLE_VALUE) CloseHandle(fixed);
    requested=fixed=INVALID_HANDLE_VALUE;
    LeaveCriticalSection(&gate); DeleteCriticalSection(&gate); initialized=0;
}
BOOL WINAPI DllMain(HINSTANCE module,DWORD reason,LPVOID reserved) {
    (void)reserved;
    if (reason==DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(module);
    return TRUE;
}
