/* Independent I386 DirectShow diagnostic. Does not load LiveMaker executables or live.dll.
 * This MinGW distribution lacks DirectShow interface declarations. The typed calls below
 * use the published COM vtable slots from Windows SDK strmif.h/control.h (32-bit ABI).
 * Output is flushed JSONL so an outer process deadline preserves the last attempted call.
 */
#define COBJMACROS
#include <windows.h>
#include <objbase.h>
#include <shellapi.h>
#include <stdio.h>
#include <string.h>
#include <wchar.h>

typedef struct Com { void **v; } Com;
typedef HRESULT (STDMETHODCALLTYPE *Query)(Com *,const GUID *,void **);
typedef ULONG (STDMETHODCALLTYPE *Release)(Com *);
typedef HRESULT (STDMETHODCALLTYPE *NoArgs)(Com *);
typedef HRESULT (STDMETHODCALLTYPE *SetLong)(Com *,LONG);
typedef HRESULT (STDMETHODCALLTYPE *OutInterface)(Com *,Com **);
typedef HRESULT (STDMETHODCALLTYPE *Next)(Com *,ULONG,Com **,ULONG *);
typedef HRESULT (STDMETHODCALLTYPE *FileCall)(Com *,LPCWSTR,const void *);
typedef HRESULT (STDMETHODCALLTYPE *AddFilter)(Com *,Com *,LPCWSTR);
typedef HRESULT (STDMETHODCALLTYPE *RenderPin)(Com *,Com *);
typedef HRESULT (STDMETHODCALLTYPE *ConnectPins)(Com *,Com *,Com *);
typedef HRESULT (STDMETHODCALLTYPE *GetBuffer)(Com *,LONG *,LONG *);
typedef HRESULT (STDMETHODCALLTYPE *Info)(Com *,void *);
typedef HRESULT (STDMETHODCALLTYPE *GetEvent)(Com *,LONG *,LONG_PTR *,LONG_PTR *,LONG);
typedef HRESULT (STDMETHODCALLTYPE *FreeEvent)(Com *,LONG,LONG_PTR,LONG_PTR);
typedef struct FilterInfo { WCHAR name[128]; Com *graph; } FilterInfo;
typedef struct PinInfo { Com *filter; int direction; WCHAR name[128]; } PinInfo;
typedef struct MediaType {
    GUID major,subtype; BOOL fixed,temporal; ULONG sample_size; GUID format;
    Com *unknown; ULONG size; BYTE *data;
} MediaType;
#define METHOD(p,n,t) ((t)((p)->v[n]))
static FILE *output;
static DWORD started;
static int video_connections;
static Com *grabber;
static void string(const char *s) {
    const unsigned char *p=(const unsigned char *)s; fputc('"',output);
    for(;*p;p++){
        if(*p=='"'||*p=='\\'){fputc('\\',output);fputc(*p,output);}
        else if(*p<32)fprintf(output,"\\u%04x",*p);else fputc(*p,output);
    }
    fputc('"',output);
}
static void wide(const WCHAR *s) {
    char utf8[4096];
    if(!WideCharToMultiByte(CP_UTF8,0,s,-1,utf8,sizeof(utf8),NULL,NULL))strcpy(utf8,"<conversion-failed>");
    string(utf8);
}
static void guid(const GUID *g) { WCHAR s[40];StringFromGUID2(g,s,40);wide(s); }
static GUID id(const WCHAR *s) { GUID g;memset(&g,0,sizeof(g));CLSIDFromString((LPOLESTR)s,&g);return g; }
static void drop(Com *p) { if(p)METHOD(p,2,Release)(p); }
static HRESULT query(Com *p,const WCHAR *iid,Com **target) { GUID g=id(iid);return METHOD(p,0,Query)(p,&g,(void **)target); }
static void begin(const char *name) { fprintf(output,"{\"event\":\"begin\",\"name\":");string(name);fprintf(output,",\"ms\":%lu}\n",(unsigned long)(GetTickCount()-started));fflush(output); }
static HRESULT result(const char *name,HRESULT hr) {
    fprintf(output,"{\"event\":\"call\",\"name\":");string(name);
    fprintf(output,",\"hr\":\"0x%08lX\",\"ms\":%lu}\n",(unsigned long)hr,(unsigned long)(GetTickCount()-started));fflush(output);return hr;
}
static void enumerate(Com *graph) {
    Com *enumerator=NULL,*filter=NULL;
    if(FAILED(result("EnumFilters",METHOD(graph,5,OutInterface)(graph,&enumerator))))return;
    while(METHOD(enumerator,3,Next)(enumerator,1,&filter,NULL)==S_OK){
        FilterInfo info;GUID cls;Com *pins=NULL,*pin=NULL;
        memset(&info,0,sizeof(info));memset(&cls,0,sizeof(cls));
        result("QueryFilterInfo",METHOD(filter,12,Info)(filter,&info));
        result("GetClassID",METHOD(filter,3,Info)(filter,&cls));
        fprintf(output,"{\"event\":\"filter\",\"name\":");wide(info.name);fprintf(output,",\"clsid\":");guid(&cls);fprintf(output,"}\n");drop(info.graph);
        if(SUCCEEDED(METHOD(filter,10,OutInterface)(filter,&pins))){
            while(METHOD(pins,3,Next)(pins,1,&pin,NULL)==S_OK){
                PinInfo pi;MediaType mt;HRESULT hr;
                memset(&pi,0,sizeof(pi));memset(&mt,0,sizeof(mt));
                METHOD(pin,8,Info)(pin,&pi);hr=METHOD(pin,7,Info)(pin,&mt);
                fprintf(output,"{\"event\":\"pin\",\"filter\":");wide(info.name);fprintf(output,",\"name\":");wide(pi.name);
                fprintf(output,",\"direction\":%d,\"connectedHr\":\"0x%08lX\"",pi.direction,(unsigned long)hr);
                if(SUCCEEDED(hr)){
                    fprintf(output,",\"major\":");guid(&mt.major);fprintf(output,",\"subtype\":");guid(&mt.subtype);
                    if(mt.major.Data1==0x73646976)video_connections++;
                }
                fprintf(output,"}\n");drop(pi.filter);drop(mt.unknown);CoTaskMemFree(mt.data);drop(pin);
            }
            drop(pins);
        }
        drop(filter);
    }
    drop(enumerator);fflush(output);
}
static HRESULT explicit_source(Com *graph,LPCWSTR path,int asf) {
    GUID cls=id(asf ? L"{187463A0-5BB7-11D3-ACBE-0080C75E246E}" : L"{E436EBB5-524F-11CE-9F53-0020AF0BA770}"),iid=id(L"{56A86895-0AD4-11CE-B03A-0020AF0BA770}");
    Com *source=NULL,*file=NULL,*pins=NULL,*pin=NULL;HRESULT hr;
    hr=result(asf ? "CreateWMAsfReader" : "CreateAsyncReader",CoCreateInstance(&cls,NULL,CLSCTX_INPROC_SERVER,&iid,(void **)&source));
    if(FAILED(hr))return hr;
    hr=result("QI.IFileSourceFilter",query(source,L"{56A868A6-0AD4-11CE-B03A-0020AF0BA770}",&file));
    if(SUCCEEDED(hr))hr=result("AddFilter.Source",METHOD(graph,3,AddFilter)(graph,source,asf ? L"Explicit WM ASF Reader" : L"Forced async source"));
    if(SUCCEEDED(hr)){begin(asf ? "WMAsfReader.Load" : "AsyncReader.Load");hr=result(asf ? "WMAsfReader.Load" : "AsyncReader.Load",METHOD(file,3,FileCall)(file,path,NULL));}
    if(SUCCEEDED(hr))hr=result("Source.EnumPins",METHOD(source,10,OutInterface)(source,&pins));
    if(SUCCEEDED(hr))while(METHOD(pins,3,Next)(pins,1,&pin,NULL)==S_OK){
        int direction=-1;METHOD(pin,9,Info)(pin,&direction);
        if(direction==1){begin("Render.AsyncOutput");hr=result("Render.AsyncOutput",METHOD(graph,12,RenderPin)(graph,pin));}
        drop(pin);if(FAILED(hr))break;
    }
    drop(pins);drop(file);drop(source);return hr;
}
static Com *first_pin(Com *filter,int wanted) {
    Com *pins=NULL,*pin=NULL;int direction;
    if(FAILED(METHOD(filter,10,OutInterface)(filter,&pins)))return NULL;
    while(METHOD(pins,3,Next)(pins,1,&pin,NULL)==S_OK){
        direction=-1;METHOD(pin,9,Info)(pin,&direction);
        if(direction==wanted){drop(pins);return pin;}drop(pin);
    }
    drop(pins);return NULL;
}
static HRESULT require_rgb24(Com *graph) {
    Com *filters=NULL,*filter=NULL,*input=NULL,*upstream=NULL,*sample=NULL,*in=NULL,*out=NULL;
    GUID cls=id(L"{C1F400A0-3F08-11D3-9F0B-006008039E37}"),iid=id(L"{56A86895-0AD4-11CE-B03A-0020AF0BA770}");
    MediaType type;HRESULT hr=E_FAIL;
    /* Insert a mandatory RGB24/VideoInfo connection into the existing video path. It
     * cannot be silently bypassed by Intelligent Connect choosing a different renderer. */
    if(SUCCEEDED(METHOD(graph,5,OutInterface)(graph,&filters))){
        while(METHOD(filters,3,Next)(filters,1,&filter,NULL)==S_OK){
            FilterInfo info;memset(&info,0,sizeof(info));METHOD(filter,12,Info)(filter,&info);
            if(!wcscmp(info.name,L"Video Renderer"))input=first_pin(filter,0);
            drop(info.graph);drop(filter);if(input)break;
        }
    }
    drop(filters);if(!input)return result("FindVideoRenderer",E_FAIL);
    hr=result("Renderer.ConnectedTo",METHOD(input,6,OutInterface)(input,&upstream));if(FAILED(hr))goto done;
    hr=result("CreateSampleGrabber",CoCreateInstance(&cls,NULL,CLSCTX_INPROC_SERVER,&iid,(void **)&sample));if(FAILED(hr))goto done;
    hr=result("QI.ISampleGrabber",query(sample,L"{6B652FFF-11FE-4FCE-92AD-0266B5D7C78F}",&grabber));if(FAILED(hr))goto done;
    memset(&type,0,sizeof(type));type.major=id(L"{73646976-0000-0010-8000-00AA00389B71}");
    type.subtype=id(L"{E436EB7D-524F-11CE-9F53-0020AF0BA770}");type.format=id(L"{05589F80-C356-11CE-BF01-00AA0055595A}");
    hr=result("SampleGrabber.RGB24.VideoInfo",METHOD(grabber,4,Info)(grabber,&type));if(FAILED(hr))goto done;
    hr=result("SampleGrabber.BufferSamples",METHOD(grabber,6,SetLong)(grabber,1));if(FAILED(hr))goto done;
    hr=result("AddFilter.SampleGrabber",METHOD(graph,3,AddFilter)(graph,sample,L"Required RGB24 probe"));if(FAILED(hr))goto done;
    in=first_pin(sample,0);out=first_pin(sample,1);if(!in||!out){hr=E_FAIL;goto done;}
    hr=result("Disconnect.VideoUpstream",METHOD(graph,9,RenderPin)(graph,upstream));if(FAILED(hr))goto done;
    hr=result("Disconnect.VideoRenderer",METHOD(graph,9,RenderPin)(graph,input));if(FAILED(hr))goto done;
    begin("Connect.RequiredRGB24");hr=result("Connect.RequiredRGB24",METHOD(graph,11,ConnectPins)(graph,upstream,in));if(FAILED(hr))goto done;
    hr=result("Connect.RGB24.Renderer",METHOD(graph,11,ConnectPins)(graph,out,input));
done:
    drop(out);drop(in);drop(sample);drop(upstream);drop(input);return hr;
}
int main(void) {
    int argc,complete=0,exit_code=2;LONG rgb24_bytes=0;WCHAR **argv=CommandLineToArgvW(GetCommandLineW(),&argc);
    GUID cls=id(L"{E436EBB3-524F-11CE-9F53-0020AF0BA770}"),iid=id(L"{56A868A9-0AD4-11CE-B03A-0020AF0BA770}");
    Com *graph=NULL,*video=NULL,*audio=NULL,*control=NULL,*events=NULL;HRESULT hr,init;
    if(sizeof(void *)!=4||argc!=4){fprintf(stderr,"Usage: DShowProbe INPUT OUTPUT.jsonl file|async|rgb24|asf (I386 only)\n");LocalFree(argv);return 64;}
    output=_wfopen(argv[2],L"wb");if(!output){LocalFree(argv);return 65;}started=GetTickCount();
    fprintf(output,"{\"event\":\"input\",\"bits\":32,\"file\":");wide(argv[1]);fprintf(output,",\"mode\":");wide(argv[3]);fprintf(output,"}\n");fflush(output);
    init=result("CoInitializeEx.STA",CoInitializeEx(NULL,COINIT_APARTMENTTHREADED));if(FAILED(init))goto done;
    hr=result("CreateFilterGraph",CoCreateInstance(&cls,NULL,CLSCTX_INPROC_SERVER,&iid,(void **)&graph));if(FAILED(hr))goto cleanup;
    if(!wcscmp(argv[3],L"file")||!wcscmp(argv[3],L"rgb24")){
        begin("RenderFile");hr=result("RenderFile",METHOD(graph,13,FileCall)(graph,argv[1],NULL));
        if(SUCCEEDED(hr)&&!wcscmp(argv[3],L"rgb24"))hr=require_rgb24(graph);
    }
    else if(!wcscmp(argv[3],L"async")||!wcscmp(argv[3],L"asf"))hr=explicit_source(graph,argv[1],!wcscmp(argv[3],L"asf"));else{hr=E_INVALIDARG;result("mode",hr);}
    enumerate(graph);if(FAILED(hr))goto cleanup;
    if(SUCCEEDED(result("QI.IVideoWindow",query(graph,L"{56A868B4-0AD4-11CE-B03A-0020AF0BA770}",&video)))){
        result("Video.AutoShow.FALSE",METHOD(video,13,SetLong)(video,0));result("Video.Visible.FALSE",METHOD(video,19,SetLong)(video,0));
    }
    if(SUCCEEDED(result("QI.IBasicAudio",query(graph,L"{56A868B3-0AD4-11CE-B03A-0020AF0BA770}",&audio))))result("Audio.Mute",METHOD(audio,7,SetLong)(audio,-10000));
    hr=result("QI.IMediaControl",query(graph,L"{56A868B1-0AD4-11CE-B03A-0020AF0BA770}",&control));if(FAILED(hr))goto cleanup;
    hr=result("QI.IMediaEvent",query(graph,L"{56A868B6-0AD4-11CE-B03A-0020AF0BA770}",&events));if(FAILED(hr))goto cleanup;
    begin("Run");hr=result("Run",METHOD(control,7,NoArgs)(control));if(FAILED(hr))goto cleanup;
    {
        DWORD wait=GetTickCount();begin("Wait.EC_COMPLETE.10000ms");
        while(GetTickCount()-wait<10000){
            LONG code=0;LONG_PTR p1=0,p2=0;MSG msg;
            hr=METHOD(events,8,GetEvent)(events,&code,&p1,&p2,100);
            if(hr==S_OK){
                fprintf(output,"{\"event\":\"mediaEvent\",\"code\":%ld,\"param1\":\"0x%08lX\",\"param2\":\"0x%08lX\"}\n",code,(unsigned long)p1,(unsigned long)p2);fflush(output);
                result("FreeEventParams",METHOD(events,12,FreeEvent)(events,code,p1,p2));
                if(code==1){complete=1;break;}if(code==2||code==3)break;
            }else if(hr!=E_ABORT){result("GetEvent",hr);break;}
            while(PeekMessageW(&msg,NULL,0,0,PM_REMOVE)){TranslateMessage(&msg);DispatchMessageW(&msg);}
        }
        result("Wait.EC_COMPLETE",complete ? S_OK : HRESULT_FROM_WIN32(WAIT_TIMEOUT));
    }
    if(grabber)result("SampleGrabber.GetCurrentBuffer",METHOD(grabber,7,GetBuffer)(grabber,&rgb24_bytes,NULL));
    exit_code=complete&&video_connections>0&&(!grabber||rgb24_bytes>0) ? 0 : 3;
cleanup:
    if(control){begin("Stop");result("Stop",METHOD(control,9,NoArgs)(control));}
    drop(grabber);drop(events);drop(control);drop(audio);drop(video);drop(graph);CoUninitialize();
done:
    fprintf(output,"{\"event\":\"result\",\"complete\":%s,\"videoConnections\":%d,\"rgb24Bytes\":%ld,\"exitCode\":%d,\"ms\":%lu}\n",complete?"true":"false",video_connections,rgb24_bytes,exit_code,(unsigned long)(GetTickCount()-started));
    fclose(output);LocalFree(argv);return exit_code;
}
