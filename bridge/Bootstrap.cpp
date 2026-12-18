#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <unknwn.h>
#include <string>

struct RuntimeHost : IUnknown {
    virtual HRESULT STDMETHODCALLTYPE Start()=0;
    virtual HRESULT STDMETHODCALLTYPE Stop()=0;
    virtual HRESULT STDMETHODCALLTYPE SetHostControl(void*)=0;
    virtual HRESULT STDMETHODCALLTYPE GetCLRControl(void**)=0;
    virtual HRESULT STDMETHODCALLTYPE UnloadAppDomain(DWORD,BOOL)=0;
    virtual HRESULT STDMETHODCALLTYPE ExecuteInAppDomain(DWORD,void*,void*)=0;
    virtual HRESULT STDMETHODCALLTYPE GetCurrentAppDomainId(DWORD*)=0;
    virtual HRESULT STDMETHODCALLTYPE ExecuteApplication(LPCWSTR,DWORD,LPCWSTR*,DWORD,LPCWSTR*,int*)=0;
    virtual HRESULT STDMETHODCALLTYPE ExecuteInDefaultAppDomain(LPCWSTR,LPCWSTR,LPCWSTR,LPCWSTR,DWORD*)=0;
};
static const GUID HostClass={0x90f1a06e,0x7712,0x4762,{0x86,0xb5,0x7a,0x5e,0xba,0x6b,0xdb,0x02}};
static const GUID HostInterface={0x90f1a06c,0x7712,0x4762,{0x86,0xb5,0x7a,0x5e,0xba,0x6b,0xdb,0x02}};
typedef HRESULT (STDAPICALLTYPE* BindRuntime)(LPCWSTR,LPCWSTR,DWORD,REFCLSID,REFIID,void**);
static HMODULE self;
BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) { self=module; DisableThreadLibraryCalls(module); }
    return TRUE;
}
extern "C" __declspec(dllexport) DWORD WINAPI StartCompanion(LPVOID parameter) {
    if (!parameter) return E_INVALIDARG;
    wchar_t path[32768]; GetModuleFileNameW(self,path,32768);
    std::wstring argument(static_cast<LPCWSTR>(parameter));
    size_t separator=argument.find(L'|');
    if(separator==std::wstring::npos) return E_INVALIDARG;
    std::wstring assembly=argument.substr(0,separator),runtime=argument.substr(separator+1);
    RuntimeHost* host=nullptr;
    HMODULE clr=GetModuleHandleW(L"mscoree.dll");
    if(!clr) return E_UNEXPECTED;
    BindRuntime bind=reinterpret_cast<BindRuntime>(GetProcAddress(clr,"CorBindToRuntimeEx"));
    if(!bind) return E_NOINTERFACE;
    HRESULT result=bind(L"v4.0.30319",L"wks",0,HostClass,HostInterface,reinterpret_cast<void**>(&host));
    DWORD managedResult=0;
    if(SUCCEEDED(result)) result=host->ExecuteInDefaultAppDomain(assembly.c_str(),L"TerrariaCompanion.AttachEntry",L"Start",runtime.c_str(),&managedResult);
    if(host) host->Release();
    return FAILED(result)?static_cast<DWORD>(result):managedResult;
}
