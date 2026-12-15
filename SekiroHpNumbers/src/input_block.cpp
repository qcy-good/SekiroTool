#define DIRECTINPUT_VERSION 0x0800
#include "input_block.h"
#include "settings.h"
#include "paths.h"
#include <Windows.h>
#include <dinput.h>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <set>
#include "MinHook.h"

namespace {

constexpr int MAX_HOOK_SLOTS = 4;

using DeviceGetStateFn = HRESULT(STDMETHODCALLTYPE*)(IDirectInputDevice8W*, DWORD, LPVOID);
using DeviceGetDataFn = HRESULT(STDMETHODCALLTYPE*)(IDirectInputDevice8W*, DWORD, DIDEVICEOBJECTDATA*, DWORD*, DWORD);

DeviceGetStateFn g_originalState[MAX_HOOK_SLOTS] = {};
DeviceGetDataFn g_originalData[MAX_HOOK_SLOTS] = {};
int g_stateSlotCount = 0;
int g_dataSlotCount = 0;

HRESULT CallStateHook(int slot, IDirectInputDevice8W* self, DWORD size, LPVOID data) {
    if (GetSettings().windowOpen) {
        if (data && size) std::memset(data, 0, size);
        return DI_OK;
    }
    return g_originalState[slot](self, size, data);
}

HRESULT CallDataHook(int slot, IDirectInputDevice8W* self, DWORD objectSize,
    DIDEVICEOBJECTDATA* events, DWORD* count, DWORD flags) {
    if (GetSettings().windowOpen) {
        if (count) *count = 0;
        return DI_OK;
    }
    return g_originalData[slot](self, objectSize, events, count, flags);
}

#define STATE_THUNK(N) \
    HRESULT STDMETHODCALLTYPE StateThunk##N(IDirectInputDevice8W* s, DWORD c, LPVOID d) { return CallStateHook(N, s, c, d); }
STATE_THUNK(0)
STATE_THUNK(1)
STATE_THUNK(2)
STATE_THUNK(3)

#define DATA_THUNK(N) \
    HRESULT STDMETHODCALLTYPE DataThunk##N(IDirectInputDevice8W* s, DWORD cb, DIDEVICEOBJECTDATA* o, DWORD* n, DWORD f) { return CallDataHook(N, s, cb, o, n, f); }
DATA_THUNK(0)
DATA_THUNK(1)
DATA_THUNK(2)
DATA_THUNK(3)

void* StateThunkForSlot(int slot) {
    switch (slot) {
    case 0: return reinterpret_cast<void*>(StateThunk0);
    case 1: return reinterpret_cast<void*>(StateThunk1);
    case 2: return reinterpret_cast<void*>(StateThunk2);
    default: return reinterpret_cast<void*>(StateThunk3);
    }
}

void* DataThunkForSlot(int slot) {
    switch (slot) {
    case 0: return reinterpret_cast<void*>(DataThunk0);
    case 1: return reinterpret_cast<void*>(DataThunk1);
    case 2: return reinterpret_cast<void*>(DataThunk2);
    default: return reinterpret_cast<void*>(DataThunk3);
    }
}

using GetAsyncKeyStateFn = SHORT(WINAPI*)(int);
using GetKeyStateFn = SHORT(WINAPI*)(int);
using GetKeyboardStateFn = BOOL(WINAPI*)(PBYTE);
using SetCursorPosFn = BOOL(WINAPI*)(int, int);
using ClipCursorFn = BOOL(WINAPI*)(const RECT*);
using GetRawInputDataFn = UINT(WINAPI*)(HRAWINPUT, UINT, LPVOID, PUINT, UINT);
using GetRawInputBufferFn = UINT(WINAPI*)(PRAWINPUT, PUINT, UINT);

GetAsyncKeyStateFn g_originalGetAsyncKeyState = nullptr;
GetKeyStateFn g_originalGetKeyState = nullptr;
GetKeyboardStateFn g_originalGetKeyboardState = nullptr;
SetCursorPosFn g_originalSetCursorPos = nullptr;
ClipCursorFn g_originalClipCursor = nullptr;
GetRawInputDataFn g_originalGetRawInputData = nullptr;
GetRawInputBufferFn g_originalGetRawInputBuffer = nullptr;

bool PassThroughKey(int vk) {
    switch (vk) {
    case VK_SHIFT: case VK_LSHIFT: case VK_RSHIFT:
    case VK_CONTROL: case VK_LCONTROL: case VK_RCONTROL:
    case VK_MENU: case VK_LMENU: case VK_RMENU:
    case VK_CAPITAL: case VK_NUMLOCK: case VK_SCROLL:
        return true;
    default:
        return false;
    }
}

SHORT WINAPI HookGetAsyncKeyState(int vk) {
    if (GetSettings().windowOpen && !PassThroughKey(vk)) return 0;
    return g_originalGetAsyncKeyState(vk);
}

SHORT WINAPI HookGetKeyState(int vk) {
    if (GetSettings().windowOpen && !PassThroughKey(vk)) return 0;
    return g_originalGetKeyState(vk);
}

BOOL WINAPI HookGetKeyboardState(PBYTE state) {
    if (GetSettings().windowOpen) {
        if (state) std::memset(state, 0, 256);
        return TRUE;
    }
    return g_originalGetKeyboardState(state);
}

BOOL WINAPI HookSetCursorPos(int x, int y) {
    if (GetSettings().windowOpen) return TRUE;
    return g_originalSetCursorPos(x, y);
}

BOOL WINAPI HookClipCursor(const RECT* rect) {
    if (GetSettings().windowOpen) return g_originalClipCursor(nullptr);
    return g_originalClipCursor(rect);
}

UINT WINAPI HookGetRawInputData(HRAWINPUT input, UINT command, LPVOID data, PUINT size, UINT headerSize) {
    if (GetSettings().windowOpen) {
        if (size) *size = 0;
        return 0;
    }
    return g_originalGetRawInputData(input, command, data, size, headerSize);
}

UINT WINAPI HookGetRawInputBuffer(PRAWINPUT data, PUINT size, UINT headerSize) {
    if (GetSettings().windowOpen) {
        if (size) *size = 0;
        return 0;
    }
    return g_originalGetRawInputBuffer(data, size, headerSize);
}

void WriteLog(const wchar_t* format, ...) {
    std::wstring path = ModuleDirectoryW() + L"input_block.log";
    FILE* file = nullptr;
    if (_wfopen_s(&file, path.c_str(), L"w") != 0 || !file) return;
    va_list args;
    va_start(args, format);
    vfwprintf(file, format, args);
    va_end(args);
    fclose(file);
}

IDirectInputDevice8W* CreateDevice(IDirectInput8W* input, REFGUID guid) {
    IDirectInputDevice8W* device = nullptr;
    if (FAILED(input->CreateDevice(guid, &device, nullptr))) return nullptr;
    return device;
}

void CollectDeviceMethods(IDirectInputDevice8W* device, std::set<void*>& stateMethods, std::set<void*>& dataMethods) {
    if (!device) return;
    void** vtableW = *reinterpret_cast<void***>(device);
    stateMethods.insert(vtableW[9]);
    dataMethods.insert(vtableW[10]);

    IDirectInputDevice8A* deviceA = nullptr;
    if (SUCCEEDED(device->QueryInterface(IID_IDirectInputDevice8A, reinterpret_cast<void**>(&deviceA))) && deviceA) {
        void** vtableA = *reinterpret_cast<void***>(deviceA);
        stateMethods.insert(vtableA[9]);
        dataMethods.insert(vtableA[10]);
        deviceA->Release();
    }
}

void InstallDirectInputHooks() {
    HMODULE dinputModule = GetModuleHandleW(L"dinput8.dll");
    if (!dinputModule) return;

    auto createFn = reinterpret_cast<HRESULT(WINAPI*)(HINSTANCE, DWORD, REFIID, LPVOID*, LPUNKNOWN)>(
        GetProcAddress(dinputModule, "DirectInput8Create"));
    if (!createFn) return;

    IDirectInput8W* input = nullptr;
    if (FAILED(createFn(GetModuleHandleW(nullptr), DIRECTINPUT_VERSION, IID_IDirectInput8W,
            reinterpret_cast<LPVOID*>(&input), nullptr)) || !input) {
        return;
    }

    std::set<void*> stateMethods;
    std::set<void*> dataMethods;
    IDirectInputDevice8W* mouse = CreateDevice(input, GUID_SysMouse);
    IDirectInputDevice8W* keyboard = CreateDevice(input, GUID_SysKeyboard);
    CollectDeviceMethods(mouse, stateMethods, dataMethods);
    CollectDeviceMethods(keyboard, stateMethods, dataMethods);

    for (void* address : stateMethods) {
        if (g_stateSlotCount >= MAX_HOOK_SLOTS) break;
        int slot = g_stateSlotCount;
        if (MH_CreateHook(address, StateThunkForSlot(slot), reinterpret_cast<LPVOID*>(&g_originalState[slot])) == MH_OK &&
            MH_EnableHook(address) == MH_OK) {
            ++g_stateSlotCount;
        }
    }
    for (void* address : dataMethods) {
        if (g_dataSlotCount >= MAX_HOOK_SLOTS) break;
        int slot = g_dataSlotCount;
        if (MH_CreateHook(address, DataThunkForSlot(slot), reinterpret_cast<LPVOID*>(&g_originalData[slot])) == MH_OK &&
            MH_EnableHook(address) == MH_OK) {
            ++g_dataSlotCount;
        }
    }

    if (mouse) mouse->Release();
    if (keyboard) keyboard->Release();
    input->Release();
}

template <typename Fn>
bool HookExport(HMODULE module, const char* name, void* detour, Fn* original) {
    FARPROC target = GetProcAddress(module, name);
    if (!target) return false;
    if (MH_CreateHook(reinterpret_cast<LPVOID>(target), detour, reinterpret_cast<LPVOID*>(original)) != MH_OK) return false;
    return MH_EnableHook(reinterpret_cast<LPVOID>(target)) == MH_OK;
}

} // namespace

bool IsPhysicalKeyDown(int virtualKey) {
    if (!g_originalGetAsyncKeyState) return false;
    return (g_originalGetAsyncKeyState(virtualKey) & 0x8000) != 0;
}

void InstallInputBlock() {
    MH_Initialize();
    InstallDirectInputHooks();

    HMODULE user32 = GetModuleHandleW(L"user32.dll");
    int hooked = 0;
    if (user32) {
        if (HookExport(user32, "GetAsyncKeyState", reinterpret_cast<void*>(HookGetAsyncKeyState), &g_originalGetAsyncKeyState)) ++hooked;
        if (HookExport(user32, "GetKeyState", reinterpret_cast<void*>(HookGetKeyState), &g_originalGetKeyState)) ++hooked;
        if (HookExport(user32, "GetKeyboardState", reinterpret_cast<void*>(HookGetKeyboardState), &g_originalGetKeyboardState)) ++hooked;
        if (HookExport(user32, "SetCursorPos", reinterpret_cast<void*>(HookSetCursorPos), &g_originalSetCursorPos)) ++hooked;
        if (HookExport(user32, "ClipCursor", reinterpret_cast<void*>(HookClipCursor), &g_originalClipCursor)) ++hooked;
        if (HookExport(user32, "GetRawInputData", reinterpret_cast<void*>(HookGetRawInputData), &g_originalGetRawInputData)) ++hooked;
        if (HookExport(user32, "GetRawInputBuffer", reinterpret_cast<void*>(HookGetRawInputBuffer), &g_originalGetRawInputBuffer)) ++hooked;
    }

    WriteLog(L"dinput state=%d data=%d  user32 hooks=%d/7\n", g_stateSlotCount, g_dataSlotCount, hooked);
}