#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <unknwn.h>

#include "font_hook.h"

namespace {

using DirectInput8Create_t = HRESULT(WINAPI*)(
    HINSTANCE hinst,
    DWORD dwVersion,
    REFIID riidltf,
    LPVOID* ppvOut,
    LPUNKNOWN punkOuter);

HMODULE g_realDInput8 = nullptr;
DirectInput8Create_t g_realDirectInput8Create = nullptr;

bool EnsureRealDInput8Loaded() {
    if (g_realDirectInput8Create) {
        return true;
    }

    wchar_t sysDir[MAX_PATH] = {};
    UINT len = GetSystemDirectoryW(sysDir, MAX_PATH);
    if (len == 0 || len >= MAX_PATH - 16) {
        return false;
    }

    wchar_t dllPath[MAX_PATH] = {};
    lstrcpyW(dllPath, sysDir);
    lstrcatW(dllPath, L"\\dinput8.dll");

    g_realDInput8 = LoadLibraryW(dllPath);
    if (!g_realDInput8) {
        return false;
    }

    g_realDirectInput8Create = reinterpret_cast<DirectInput8Create_t>(
        GetProcAddress(g_realDInput8, "DirectInput8Create"));
    return g_realDirectInput8Create != nullptr;
}

} // namespace

extern "C" HRESULT WINAPI Proxy_DirectInput8Create(
    HINSTANCE hinst,
    DWORD dwVersion,
    REFIID riidltf,
    LPVOID* ppvOut,
    LPUNKNOWN punkOuter) {
    if (!EnsureRealDInput8Loaded()) {
        return E_FAIL;
    }
    return g_realDirectInput8Create(hinst, dwVersion, riidltf, ppvOut, punkOuter);
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD reason, LPVOID /*lpReserved*/) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hModule);
        re2zh::InitializeHooks();
    } else if (reason == DLL_PROCESS_DETACH) {
        re2zh::ShutdownHooks();
        if (g_realDInput8) {
            FreeLibrary(g_realDInput8);
            g_realDInput8 = nullptr;
            g_realDirectInput8Create = nullptr;
        }
    }
    return TRUE;
}
