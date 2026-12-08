#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shobjidl.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <strsafe.h>
#include <string>
#include <vector>
#include <atomic>
#include <new>

#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "ole32.lib")

// FileLabs modern Windows 11 Explorer commands. Keep menu-query methods cheap;
// file operations are delegated to the out-of-process WPF application on Invoke.
static HMODULE g_module;
static std::atomic<long> g_objects{0};
static const CLSID CLSID_Copy = {0x9f6b6e11,0x2a19,0x4b30,{0x9d,0x42,0x61,0x8b,0x71,0x31,0x20,0x01}};
static const CLSID CLSID_Move = {0x9f6b6e12,0x2a19,0x4b30,{0x9d,0x42,0x61,0x8b,0x71,0x31,0x20,0x02}};
static const CLSID CLSID_Hash = {0x9f6b6e13,0x2a19,0x4b30,{0x9d,0x42,0x61,0x8b,0x71,0x31,0x20,0x03}};

static std::wstring Quote(const std::wstring& s) {
    std::wstring q=L"\"";
    for (wchar_t c : s) { if (c==L'\"') q+=L"\\\""; else q+=c; }
    return q+L"\"";
}
static std::wstring AppPath() {
    wchar_t path[32768]{};
    GetModuleFileNameW(g_module,path,32768);
    std::wstring p(path);
    auto slash=p.find_last_of(L"\\/");
    return slash==std::wstring::npos ? L"FileLabs.exe" : p.substr(0,slash+1)+L"FileLabs.exe";
}
class Command final : public IExplorerCommand {
    std::atomic<ULONG> refs{1};
    int action;
public:
    explicit Command(int a):action(a){++g_objects;}
    ~Command(){--g_objects;}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if(!ppv) return E_POINTER; *ppv=nullptr;
        if(IsEqualIID(riid,IID_IUnknown)||IsEqualIID(riid,IID_IExplorerCommand)){*ppv=static_cast<IExplorerCommand*>(this);AddRef();return S_OK;}
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return ++refs;}
    ULONG STDMETHODCALLTYPE Release() override{ULONG n=--refs;if(!n)delete this;return n;}
    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray*,PWSTR* title) override {
        if(!title)return E_POINTER;
        return SHStrDupW(action==0?L"Copy with FileLabs":action==1?L"Move with FileLabs":L"Calculate hashes with FileLabs",title);
    }
    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray*,PWSTR* icon) override {
        if(!icon)return E_POINTER; *icon=nullptr; return E_NOTIMPL;
    }
    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray*,PWSTR* tip) override {if(tip)*tip=nullptr;return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID* guid) override {if(!guid)return E_POINTER;*guid=GUID_NULL;return S_OK;}
    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray*,BOOL,EXPCMDSTATE* state) override {if(!state)return E_POINTER;*state=ECS_ENABLED;return S_OK;}
    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS* flags) override {if(!flags)return E_POINTER;*flags=ECF_DEFAULT;return S_OK;}
    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand** commands) override {if(!commands)return E_POINTER;*commands=nullptr;return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray* items,IBindCtx*) override {
        if(!items)return E_INVALIDARG;
        DWORD count=0; HRESULT hr=items->GetCount(&count); if(FAILED(hr))return hr;
        std::wstring args=action==0?L" --explorer-copy":action==1?L" --explorer-move":L" --explorer-hash \"SHA-256\"";
        for(DWORD i=0;i<count;i++){
            IShellItem* item=nullptr; if(FAILED(items->GetItemAt(i,&item)))continue;
            PWSTR path=nullptr;
            if(SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH,&path)) && path){args+=L" "+Quote(path);CoTaskMemFree(path);}
            item->Release();
        }
        if(args.find(L" ",args.find(L"--explorer-"))==std::wstring::npos)return E_FAIL;
        auto exe=AppPath();
        SHELLEXECUTEINFOW sei{sizeof(sei)}; sei.fMask=SEE_MASK_FLAG_NO_UI; sei.lpVerb=L"open"; sei.lpFile=exe.c_str(); sei.lpParameters=args.c_str(); sei.nShow=SW_SHOWNORMAL;
        return ShellExecuteExW(&sei)?S_OK:HRESULT_FROM_WIN32(GetLastError());
    }
};
class Factory final:public IClassFactory{
    std::atomic<ULONG> refs{1}; int action;
public:
    explicit Factory(int a):action(a){}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid,void**ppv)override{if(!ppv)return E_POINTER;*ppv=nullptr;if(IsEqualIID(riid,IID_IUnknown)||IsEqualIID(riid,IID_IClassFactory)){*ppv=this;AddRef();return S_OK;}return E_NOINTERFACE;}
    ULONG STDMETHODCALLTYPE AddRef()override{return ++refs;}
    ULONG STDMETHODCALLTYPE Release()override{ULONG n=--refs;if(!n)delete this;return n;}
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer,REFIID riid,void**ppv)override{if(outer)return CLASS_E_NOAGGREGATION;auto*c=new(std::nothrow)Command(action);if(!c)return E_OUTOFMEMORY;HRESULT hr=c->QueryInterface(riid,ppv);c->Release();return hr;}
    HRESULT STDMETHODCALLTYPE LockServer(BOOL)override{return S_OK;}
};
extern "C" HRESULT __declspec(dllexport) __stdcall DllGetClassObject(REFCLSID clsid,REFIID riid,void**ppv){
    int action=IsEqualCLSID(clsid,CLSID_Copy)?0:IsEqualCLSID(clsid,CLSID_Move)?1:IsEqualCLSID(clsid,CLSID_Hash)?2:-1;
    if(action<0)return CLASS_E_CLASSNOTAVAILABLE;
    auto*f=new(std::nothrow)Factory(action);if(!f)return E_OUTOFMEMORY;HRESULT hr=f->QueryInterface(riid,ppv);f->Release();return hr;
}
extern "C" HRESULT __declspec(dllexport) __stdcall DllCanUnloadNow(){return g_objects.load()==0?S_OK:S_FALSE;}
BOOL WINAPI DllMain(HINSTANCE h,DWORD reason,LPVOID){if(reason==DLL_PROCESS_ATTACH){g_module=h;DisableThreadLibraryCalls(h);}return TRUE;}
