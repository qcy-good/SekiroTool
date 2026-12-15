#include <Windows.h>
#include <d3d11.h>
#include <dxgi.h>
#include "kiero.h"
#include "imgui.h"
#include "imgui_impl_dx11.h"
#include "imgui_impl_win32.h"
#include "paths.h"
#include "settings.h"
#include "font_picker.h"
#include "input_block.h"
#include "overlay.h"

extern LRESULT ImGui_ImplWin32_WndProcHandler(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam);

namespace {

using PresentFn = HRESULT(__stdcall*)(IDXGISwapChain*, UINT, UINT);

PresentFn g_originalPresent = nullptr;
WNDPROC g_originalWndProc = nullptr;
ID3D11Device* g_device = nullptr;
ID3D11DeviceContext* g_context = nullptr;
ID3D11RenderTargetView* g_backbufferRtv = nullptr;
HWND g_window = nullptr;
bool g_overlayReady = false;

LRESULT CALLBACK HookWndProc(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam) {
    ImGui_ImplWin32_WndProcHandler(hWnd, msg, wParam, lParam);

    if (GetSettings().windowOpen) {
        switch (msg) {
        case WM_MOUSEMOVE:
        case WM_LBUTTONDOWN: case WM_LBUTTONUP: case WM_LBUTTONDBLCLK:
        case WM_RBUTTONDOWN: case WM_RBUTTONUP: case WM_RBUTTONDBLCLK:
        case WM_MBUTTONDOWN: case WM_MBUTTONUP: case WM_MBUTTONDBLCLK:
        case WM_XBUTTONDOWN: case WM_XBUTTONUP: case WM_XBUTTONDBLCLK:
        case WM_MOUSEWHEEL: case WM_MOUSEHWHEEL:
        case WM_KEYDOWN: case WM_KEYUP:
        case WM_SYSKEYDOWN: case WM_SYSKEYUP:
        case WM_CHAR:
            return 0;
        case WM_INPUT:
            DefWindowProcW(hWnd, msg, wParam, lParam);
            return 0;
        default:
            break;
        }
    }

    return CallWindowProcW(g_originalWndProc, hWnd, msg, wParam, lParam);
}

bool InitializeOverlay(IDXGISwapChain* swapChain) {
    if (FAILED(swapChain->GetDevice(__uuidof(ID3D11Device), reinterpret_cast<void**>(&g_device)))) return false;
    g_device->GetImmediateContext(&g_context);

    DXGI_SWAP_CHAIN_DESC swapDesc{};
    swapChain->GetDesc(&swapDesc);
    g_window = swapDesc.OutputWindow;

    ID3D11Texture2D* backBuffer = nullptr;
    if (FAILED(swapChain->GetBuffer(0, __uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&backBuffer)))) return false;
    HRESULT rtvResult = g_device->CreateRenderTargetView(backBuffer, nullptr, &g_backbufferRtv);
    backBuffer->Release();
    if (FAILED(rtvResult)) return false;

    RECT rect{};
    GetWindowRect(g_window, &rect);

    ImGui::CreateContext();
    ImGuiIO& io = ImGui::GetIO();
    io.ConfigFlags = ImGuiConfigFlags_NoMouseCursorChange;
    InitializeImGuiFonts(static_cast<float>(rect.right - rect.left), static_cast<float>(rect.bottom - rect.top));
    ImGui_ImplWin32_Init(g_window);
    ImGui_ImplDX11_Init(g_device, g_context);
    LoadSettings();

    g_originalWndProc = reinterpret_cast<WNDPROC>(
        SetWindowLongPtrW(g_window, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(HookWndProc)));
    g_overlayReady = true;
    return true;
}

HRESULT __stdcall HookPresent(IDXGISwapChain* swapChain, UINT syncInterval, UINT flags) {
    if (!g_overlayReady) {
        if (!InitializeOverlay(swapChain)) {
            return g_originalPresent(swapChain, syncInterval, flags);
        }
    }

    ImGui_ImplDX11_NewFrame();
    ImGui_ImplWin32_NewFrame();

    if (GetSettings().windowOpen) {
        ImGuiIO& io = ImGui::GetIO();
        io.MouseDown[0] = IsPhysicalKeyDown(VK_LBUTTON);
        io.MouseDown[1] = IsPhysicalKeyDown(VK_RBUTTON);
        io.MouseDown[2] = IsPhysicalKeyDown(VK_MBUTTON);
        if (io.MousePos.x < -1.0e30f) {
            POINT cursor{};
            if (GetCursorPos(&cursor) && ScreenToClient(g_window, &cursor)) {
                io.MousePos = ImVec2(static_cast<float>(cursor.x), static_cast<float>(cursor.y));
            }
        }
    }

    ImGui::NewFrame();
    RenderHud(g_window);
    UpdateSettingsWindow();
    ImGui::Render();

    g_context->OMSetRenderTargets(1, &g_backbufferRtv, nullptr);
    ImGui_ImplDX11_RenderDrawData(ImGui::GetDrawData());
    return g_originalPresent(swapChain, syncInterval, flags);
}

DWORD WINAPI MainThread(LPVOID reserved) {
    InstallInputBlock();

    while (kiero::init(kiero::RenderType::D3D11) != kiero::Status::Success) {
        Sleep(10);
    }
    kiero::bind(8, reinterpret_cast<void**>(&g_originalPresent), HookPresent);
    return 0;
}

} // namespace

BOOL WINAPI DllMain(HMODULE module, DWORD reason, LPVOID reserved) {
    switch (reason) {
    case DLL_PROCESS_ATTACH:
        g_selfModule = module;
        DisableThreadLibraryCalls(module);
        CreateThread(nullptr, 0, MainThread, module, 0, nullptr);
        break;
    case DLL_PROCESS_DETACH:
        kiero::shutdown();
        break;
    default:
        break;
    }
    return TRUE;
}