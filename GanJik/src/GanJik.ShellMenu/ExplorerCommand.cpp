#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shobjidl.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <objbase.h>
#include <strsafe.h>
#include <new>

// {7A4D8B92-3E1F-4C6A-9B2D-8F5E1A3C7D04}
static const CLSID CLSID_AlbumPlayerCommand =
    { 0x7a4d8b92, 0x3e1f, 0x4c6a, { 0x9b, 0x2d, 0x8f, 0x5e, 0x1a, 0x3c, 0x7d, 0x04 } };

static HINSTANCE g_hInst = nullptr;
static volatile LONG g_dllRefs = 0;

static void DllAddRef() { InterlockedIncrement(&g_dllRefs); }
static void DllRelease() { InterlockedDecrement(&g_dllRefs); }

static bool ReadHiddenFlag() {
    DWORD val = 0, size = sizeof(val), type = 0;
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\PyeongsaengAlbum", L"ExplorerMenuHidden",
            RRF_RT_REG_DWORD, &type, &val, &size) == ERROR_SUCCESS) {
        return val != 0;
    }
    return false;
}

static bool ReadCustomTitle(wchar_t* buf, DWORD chars) {
    DWORD bytes = chars * sizeof(wchar_t), type = 0;
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\PyeongsaengAlbum", L"ExplorerMenuTitle",
            RRF_RT_REG_SZ, &type, buf, &bytes) == ERROR_SUCCESS && buf[0] != L'\0') {
        return true;
    }
    return false;
}

static bool GetExePath(wchar_t* outPath, DWORD outChars) {
    if (!GetModuleFileNameW(g_hInst, outPath, outChars)) return false;
    wchar_t* slash = wcsrchr(outPath, L'\\');
    if (!slash) return false;
    *(slash + 1) = L'\0';
    return SUCCEEDED(StringCchCatW(outPath, outChars, L"AlbumPlayer.exe"));
}

static HRESULT GetFolderFromSite(IUnknown* site, PWSTR* outPath) {
    *outPath = nullptr;
    if (!site) return E_FAIL;

    IServiceProvider* sp = nullptr;
    HRESULT hr = site->QueryInterface(IID_PPV_ARGS(&sp));
    if (FAILED(hr)) return hr;

    IShellBrowser* browser = nullptr;
    hr = sp->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&browser));
    sp->Release();
    if (FAILED(hr)) return hr;

    IShellView* view = nullptr;
    hr = browser->QueryActiveShellView(&view);
    browser->Release();
    if (FAILED(hr)) return hr;

    IFolderView2* fv = nullptr;
    hr = view->QueryInterface(IID_PPV_ARGS(&fv));
    view->Release();
    if (FAILED(hr)) return hr;

    IPersistFolder2* pf = nullptr;
    hr = fv->GetFolder(IID_PPV_ARGS(&pf));
    fv->Release();
    if (FAILED(hr)) return hr;

    PIDLIST_ABSOLUTE pidl = nullptr;
    hr = pf->GetCurFolder(&pidl);
    pf->Release();
    if (FAILED(hr) || !pidl) return FAILED(hr) ? hr : E_FAIL;

    wchar_t buf[MAX_PATH * 4] = {};
    if (SHGetPathFromIDListW(pidl, buf) && buf[0] != L'\0') {
        hr = SHStrDupW(buf, outPath);
    } else {
        hr = E_FAIL;
    }
    CoTaskMemFree(pidl);
    return hr;
}

class AlbumPlayerCommand final : public IExplorerCommand, public IObjectWithSite {
    volatile LONG m_refs = 1;
    IUnknown* m_site = nullptr;

    ~AlbumPlayerCommand() {
        if (m_site) m_site->Release();
        DllRelease();
    }

public:
    AlbumPlayerCommand() { DllAddRef(); }

    // IUnknown
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IExplorerCommand)) {
            *ppv = static_cast<IExplorerCommand*>(this);
        } else if (IsEqualIID(riid, IID_IObjectWithSite)) {
            *ppv = static_cast<IObjectWithSite*>(this);
        } else {
            return E_NOINTERFACE;
        }
        AddRef();
        return S_OK;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&m_refs)); }

    IFACEMETHODIMP_(ULONG) Release() override {
        ULONG r = static_cast<ULONG>(InterlockedDecrement(&m_refs));
        if (r == 0) delete this;
        return r;
    }

    // IObjectWithSite
    IFACEMETHODIMP SetSite(IUnknown* pUnkSite) override {
        if (m_site) m_site->Release();
        m_site = pUnkSite;
        if (m_site) m_site->AddRef();
        return S_OK;
    }

    IFACEMETHODIMP GetSite(REFIID riid, void** ppvSite) override {
        if (!ppvSite) return E_POINTER;
        *ppvSite = nullptr;
        if (!m_site) return E_FAIL;
        return m_site->QueryInterface(riid, ppvSite);
    }

    // IExplorerCommand (never reads the selected file or touches disk while opening the menu)
    IFACEMETHODIMP GetTitle(IShellItemArray*, LPWSTR* ppszName) override {
        if (!ppszName) return E_POINTER;
        wchar_t custom[128] = {};
        if (ReadCustomTitle(custom, 128)) return SHStrDupW(custom, ppszName);
        bool ko = PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_KOREAN;
        return SHStrDupW(ko ? L"\xC568\xBC94 \xD50C\xB808\xC774\xC5B4\xB85C \xC5F4\xAE30" : L"Open with Album Player", ppszName);
    }

    IFACEMETHODIMP GetIcon(IShellItemArray*, LPWSTR* ppszIcon) override {
        if (!ppszIcon) return E_POINTER;
        *ppszIcon = nullptr;
        wchar_t exe[MAX_PATH * 2] = {};
        if (!GetExePath(exe, ARRAYSIZE(exe))) return E_FAIL;
        wchar_t icon[MAX_PATH * 2 + 8] = {};
        if (FAILED(StringCchPrintfW(icon, ARRAYSIZE(icon), L"%s,0", exe))) return E_FAIL;
        return SHStrDupW(icon, ppszIcon);
    }

    IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* ppszInfotip) override {
        if (!ppszInfotip) return E_POINTER;
        *ppszInfotip = nullptr;
        return E_NOTIMPL;
    }

    IFACEMETHODIMP GetCanonicalName(GUID* pguidCommandName) override {
        if (!pguidCommandName) return E_POINTER;
        *pguidCommandName = CLSID_AlbumPlayerCommand;
        return S_OK;
    }

    IFACEMETHODIMP GetState(IShellItemArray*, BOOL, EXPCMDSTATE* pCmdState) override {
        if (!pCmdState) return E_POINTER;
        *pCmdState = ReadHiddenFlag() ? ECS_HIDDEN : ECS_ENABLED;
        return S_OK;
    }

    IFACEMETHODIMP Invoke(IShellItemArray* psiItemArray, IBindCtx*) override {
        PWSTR target = nullptr;
        if (psiItemArray) {
            DWORD count = 0;
            if (SUCCEEDED(psiItemArray->GetCount(&count)) && count > 0) {
                IShellItem* item = nullptr;
                if (SUCCEEDED(psiItemArray->GetItemAt(0, &item)) && item) {
                    item->GetDisplayName(SIGDN_FILESYSPATH, &target);
                    item->Release();
                }
            }
        }
        if (!target) {
            GetFolderFromSite(m_site, &target);
        }

        wchar_t exe[MAX_PATH * 2] = {};
        if (!GetExePath(exe, ARRAYSIZE(exe))) {
            if (target) CoTaskMemFree(target);
            return E_FAIL;
        }

        // Trailing backslash in a quoted folder root (e.g. "D:\") would escape the closing quote in argv.
        wchar_t cmd[MAX_PATH * 6] = {};
        if (target && target[0] != L'\0') {
            size_t len = wcslen(target);
            while (len > 3 && target[len - 1] == L'\\') target[--len] = L'\0';
            if (len == 3 && target[1] == L':' && target[2] == L'\\') {
                StringCchPrintfW(cmd, ARRAYSIZE(cmd), L"\"%s\" \"%s\\\"", exe, target);
            } else {
                StringCchPrintfW(cmd, ARRAYSIZE(cmd), L"\"%s\" \"%s\"", exe, target);
            }
        } else {
            StringCchPrintfW(cmd, ARRAYSIZE(cmd), L"\"%s\"", exe);
        }
        if (target) CoTaskMemFree(target);

        STARTUPINFOW si = {};
        si.cb = sizeof(si);
        PROCESS_INFORMATION pi = {};
        if (CreateProcessW(exe, cmd, nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi)) {
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return S_OK;
        }
        return HRESULT_FROM_WIN32(GetLastError());
    }

    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* pFlags) override {
        if (!pFlags) return E_POINTER;
        *pFlags = ECF_DEFAULT;
        return S_OK;
    }

    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** ppEnum) override {
        if (!ppEnum) return E_POINTER;
        *ppEnum = nullptr;
        return E_NOTIMPL;
    }
};

class CommandFactory final : public IClassFactory {
    volatile LONG m_refs = 1;
    ~CommandFactory() { DllRelease(); }

public:
    CommandFactory() { DllAddRef(); }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory)) {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        return E_NOINTERFACE;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&m_refs)); }

    IFACEMETHODIMP_(ULONG) Release() override {
        ULONG r = static_cast<ULONG>(InterlockedDecrement(&m_refs));
        if (r == 0) delete this;
        return r;
    }

    IFACEMETHODIMP CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (pUnkOuter) return CLASS_E_NOAGGREGATION;
        auto* cmd = new (std::nothrow) AlbumPlayerCommand();
        if (!cmd) return E_OUTOFMEMORY;
        HRESULT hr = cmd->QueryInterface(riid, ppv);
        cmd->Release();
        return hr;
    }

    IFACEMETHODIMP LockServer(BOOL fLock) override {
        if (fLock) DllAddRef(); else DllRelease();
        return S_OK;
    }
};

BOOL APIENTRY DllMain(HINSTANCE hInst, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_hInst = hInst;
        DisableThreadLibraryCalls(hInst);
    }
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, LPVOID* ppv) {
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (!IsEqualCLSID(rclsid, CLSID_AlbumPlayerCommand)) return CLASS_E_CLASSNOTAVAILABLE;
    auto* factory = new (std::nothrow) CommandFactory();
    if (!factory) return E_OUTOFMEMORY;
    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

STDAPI DllCanUnloadNow() {
    return g_dllRefs == 0 ? S_OK : S_FALSE;
}
