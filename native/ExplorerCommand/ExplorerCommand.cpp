#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shobjidl.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <string>
#include <cstdio>
#include <vector>
#include <atomic>
#include <new>

#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "ole32.lib")

static HMODULE g_module;
static std::atomic<long> g_objects{0};
static const CLSID CLSID_Copy = {0x9f6b6e11,0x2a19,0x4b30,{0x9d,0x42,0x61,0x8b,0x71,0x31,0x20,0x01}};
static const CLSID CLSID_Move = {0x9f6b6e12,0x2a19,0x4b30,{0x9d,0x42,0x61,0x8b,0x71,0x31,0x20,0x02}};
static const CLSID CLSID_Hash = {0x9f6b6e13,0x2a19,0x4b30,{0x9d,0x42,0x61,0x8b,0x71,0x31,0x20,0x03}};
static const wchar_t* HASHES[] = {L"CRC-32",L"CRC-64",L"XXH64",L"MD5",L"SHA-1",L"SHA-256",L"SHA-384",L"SHA-512",L"SHA3-256",L"xxHash3"};

static std::wstring Quote(const std::wstring& s) {
    std::wstring q=L"\""; unsigned slashes=0;
    for(wchar_t c:s) {
        if(c==L'\\') { ++slashes; continue; }
        if(c==L'"') { q.append(slashes*2+1,L'\\'); q+=L'"'; slashes=0; continue; }
        q.append(slashes,L'\\'); slashes=0; q+=c;
    }
    q.append(slashes*2,L'\\'); q+=L'"'; return q;
}
static std::wstring AppPath() {
    wchar_t path[32768]{}; GetModuleFileNameW(g_module,path,32768);
    std::wstring p(path); auto slash=p.find_last_of(L"\\/");
    return slash==std::wstring::npos?L"FileLabs.exe":p.substr(0,slash+1)+L"FileLabs.exe";
}

// A command that looks like it does nothing: %TEMP%\FileLabs-explorer-invoke.txt says whether Explorer reached
// this DLL, and what the launch returned. The app writes its side to FileLabs-explorer-launch.txt.
static void Log(const std::wstring& text) {
    wchar_t dir[MAX_PATH]{};
    if(!GetTempPathW(MAX_PATH,dir)) return;
    std::wstring path=std::wstring(dir)+L"FileLabs-explorer-invoke.txt";
    HANDLE file=CreateFileW(path.c_str(),FILE_APPEND_DATA,FILE_SHARE_READ|FILE_SHARE_WRITE,nullptr,OPEN_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
    if(file==INVALID_HANDLE_VALUE) return;
    SYSTEMTIME t{}; GetLocalTime(&t);
    wchar_t stamp[64]{};
    swprintf_s(stamp,L"%04u-%02u-%02u %02u:%02u:%02u ",t.wYear,t.wMonth,t.wDay,t.wHour,t.wMinute,t.wSecond);
    std::wstring line=std::wstring(stamp)+text+L"\r\n";
    int size=WideCharToMultiByte(CP_UTF8,0,line.c_str(),(int)line.size(),nullptr,0,nullptr,nullptr);
    if(size>0){
        std::string utf8(size,'\0');
        WideCharToMultiByte(CP_UTF8,0,line.c_str(),(int)line.size(),&utf8[0],size,nullptr,nullptr);
        DWORD written=0;
        WriteFile(file,utf8.data(),(DWORD)utf8.size(),&written,nullptr);
    }
    CloseHandle(file);
}

class Command final : public IExplorerCommand {
    std::atomic<ULONG> refs{1}; int action; int algorithm;
public:
    explicit Command(int a,int h=-1):action(a),algorithm(h){++g_objects;}
    ~Command(){--g_objects;}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid,void**ppv) override {
        if(!ppv)return E_POINTER; *ppv=nullptr;
        if(IsEqualIID(riid,IID_IUnknown)||IsEqualIID(riid,IID_IExplorerCommand)){*ppv=static_cast<IExplorerCommand*>(this);AddRef();return S_OK;}
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return ++refs;}
    ULONG STDMETHODCALLTYPE Release() override{ULONG n=--refs;if(!n)delete this;return n;}
    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray*,PWSTR*title) override {
        if(!title)return E_POINTER;
        const wchar_t* t=action==0?L"Copy with FileLabs":action==1?L"Move with FileLabs":action==2?L"Calculate hashes with FileLabs":HASHES[algorithm];
        return SHStrDupW(t,title);
    }
    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray*,PWSTR*icon) override{if(!icon)return E_POINTER;*icon=nullptr;return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray*,PWSTR*tip) override{if(tip)*tip=nullptr;return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID*guid) override{if(!guid)return E_POINTER;*guid=GUID_NULL;return S_OK;}
    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray*,BOOL,EXPCMDSTATE*state) override{if(!state)return E_POINTER;*state=ECS_ENABLED;return S_OK;}
    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS*flags) override{if(!flags)return E_POINTER;*flags=action==2?ECF_HASSUBCOMMANDS:ECF_DEFAULT;return S_OK;}
    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand**commands) override;
    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray*items,IBindCtx*) override {
        if(!items)return E_INVALIDARG;
        DWORD count=0; HRESULT hr=items->GetCount(&count); if(FAILED(hr))return hr;
        // Copy and move go the same way as the classic commands: a folder picker, then a transfer
        // in the background, so the main window never opens. Hash opens its own results window.
        std::wstring args=action==0?L" --explorer-background-copy":action==1?L" --explorer-background-move":L" --explorer-hash "+Quote(HASHES[algorithm<0?5:algorithm]);
        bool found=false;
        for(DWORD i=0;i<count;i++){
            IShellItem*item=nullptr; if(FAILED(items->GetItemAt(i,&item)))continue;
            PWSTR path=nullptr;
            if(SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH,&path))&&path){args+=L" "+Quote(path);found=true;CoTaskMemFree(path);}
            item->Release();
        }
        if(!found){Log(L"invoke "+std::to_wstring(action)+L": no filesystem path in the selection");return E_FAIL;}
        auto exe=AppPath();
        // Explorer runs this DLL in a surrogate process: ShellExecuteEx is the normal way out, and a plain
        // CreateProcess is the way when the shell refuses it.
        SHELLEXECUTEINFOW sei{sizeof(sei)};
        sei.fMask=SEE_MASK_FLAG_NO_UI|SEE_MASK_NOASYNC;sei.lpVerb=L"open";sei.lpFile=exe.c_str();sei.lpParameters=args.c_str();sei.nShow=SW_SHOWNORMAL;
        std::wstring result;
        if(ShellExecuteExW(&sei)) result=L"shell start ok";
        else {
            DWORD shellError=GetLastError();
            STARTUPINFOW si{sizeof(si)}; PROCESS_INFORMATION pi{};
            std::wstring command=Quote(exe)+args;
            if(CreateProcessW(exe.c_str(),command.data(),nullptr,nullptr,FALSE,0,nullptr,nullptr,&si,&pi)){
                CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
                result=L"shell start failed "+std::to_wstring(shellError)+L", CreateProcess ok";
            } else {
                DWORD processError=GetLastError();
                Log(L"invoke "+std::to_wstring(action)+L": shell "+std::to_wstring(shellError)+L", process "+std::to_wstring(processError)+L" "+args);
                return HRESULT_FROM_WIN32(shellError?shellError:processError);
            }
        }
        Log(L"invoke "+std::to_wstring(action)+L": "+result+L" "+args);
        return S_OK;
    }
};

class CommandEnumerator final : public IEnumExplorerCommand {
    std::atomic<ULONG> refs{1}; ULONG index=0; std::vector<IExplorerCommand*> items;
public:
    CommandEnumerator(){for(int i=0;i<10;i++){auto*c=new(std::nothrow)Command(3,i);if(c)items.push_back(c);}}
    ~CommandEnumerator(){for(auto*p:items)p->Release();}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid,void**ppv) override{if(!ppv)return E_POINTER;*ppv=nullptr;if(IsEqualIID(riid,IID_IUnknown)||IsEqualIID(riid,IID_IEnumExplorerCommand)){*ppv=this;AddRef();return S_OK;}return E_NOINTERFACE;}
    ULONG STDMETHODCALLTYPE AddRef() override{return ++refs;}
    ULONG STDMETHODCALLTYPE Release() override{ULONG n=--refs;if(!n)delete this;return n;}
    HRESULT STDMETHODCALLTYPE Next(ULONG c,IExplorerCommand**out,ULONG*fetched) override{
        if(!out)return E_POINTER; ULONG n=0;
        while(n<c&&index<items.size()){out[n]=items[index++];out[n]->AddRef();++n;}
        if(fetched)*fetched=n; else if(c!=1)return E_POINTER;
        return n==c?S_OK:S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE Skip(ULONG c) override{ULONG remain=(ULONG)items.size()-index;ULONG n=(c<remain?c:remain);index+=n;return n==c?S_OK:S_FALSE;}
    HRESULT STDMETHODCALLTYPE Reset() override{index=0;return S_OK;}
    HRESULT STDMETHODCALLTYPE Clone(IEnumExplorerCommand**out) override{
        if(!out)return E_POINTER;auto*e=new(std::nothrow)CommandEnumerator();if(!e)return E_OUTOFMEMORY;e->index=index;*out=e;return S_OK;
    }
};
HRESULT Command::EnumSubCommands(IEnumExplorerCommand**commands){
    if(!commands)return E_POINTER;*commands=nullptr;if(action!=2)return E_NOTIMPL;
    auto*e=new(std::nothrow)CommandEnumerator();if(!e)return E_OUTOFMEMORY;*commands=e;return S_OK;
}

class Factory final:public IClassFactory{
    std::atomic<ULONG> refs{1};int action;
public:
    explicit Factory(int a):action(a){}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid,void**ppv)override{if(!ppv)return E_POINTER;*ppv=nullptr;if(IsEqualIID(riid,IID_IUnknown)||IsEqualIID(riid,IID_IClassFactory)){*ppv=this;AddRef();return S_OK;}return E_NOINTERFACE;}
    ULONG STDMETHODCALLTYPE AddRef()override{return ++refs;}
    ULONG STDMETHODCALLTYPE Release()override{ULONG n=--refs;if(!n)delete this;return n;}
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown*outer,REFIID riid,void**ppv)override{if(outer)return CLASS_E_NOAGGREGATION;auto*c=new(std::nothrow)Command(action);if(!c)return E_OUTOFMEMORY;HRESULT hr=c->QueryInterface(riid,ppv);c->Release();return hr;}
    HRESULT STDMETHODCALLTYPE LockServer(BOOL)override{return S_OK;}
};

// Export aliases are declared in the module-definition file to avoid colliding with
// the Windows SDK's own declarations of these COM entry points.
extern "C" HRESULT WINAPI FileLabsGetClassObject(REFCLSID clsid,REFIID riid,void**ppv){
    int action=IsEqualCLSID(clsid,CLSID_Copy)?0:IsEqualCLSID(clsid,CLSID_Move)?1:IsEqualCLSID(clsid,CLSID_Hash)?2:-1;
    Log(L"class object asked: "+(action<0?std::wstring(L"unknown"):std::to_wstring(action)));
    if(action<0)return CLASS_E_CLASSNOTAVAILABLE;
    auto*f=new(std::nothrow)Factory(action);if(!f)return E_OUTOFMEMORY;HRESULT hr=f->QueryInterface(riid,ppv);f->Release();return hr;
}
extern "C" HRESULT WINAPI FileLabsCanUnloadNow(){return g_objects.load()==0?S_OK:S_FALSE;}
BOOL WINAPI DllMain(HINSTANCE h,DWORD reason,LPVOID){if(reason==DLL_PROCESS_ATTACH){g_module=h;DisableThreadLibraryCalls(h);}return TRUE;}
