#include "paths.h"
#include <vector>

HMODULE g_selfModule = nullptr;

std::wstring ModuleDirectoryW() {
    std::wstring buffer(32768, L'\0');
    DWORD len = GetModuleFileNameW(g_selfModule, buffer.data(), static_cast<DWORD>(buffer.size()));
    if (len == 0) return std::wstring();
    buffer.resize(len);
    size_t slash = buffer.find_last_of(L"\\/");
    if (slash == std::wstring::npos) return std::wstring();
    buffer.erase(slash + 1);
    return buffer;
}

std::string Utf8FromWide(const std::wstring& text) {
    if (text.empty()) return std::string();
    int needed = WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr);
    if (needed <= 0) return std::string();
    std::string out(static_cast<size_t>(needed), '\0');
    WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), out.data(), needed, nullptr, nullptr);
    return out;
}

std::wstring WideFromUtf8(const std::string& text) {
    if (text.empty()) return std::wstring();
    int needed = MultiByteToWideChar(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), nullptr, 0);
    if (needed <= 0) return std::wstring();
    std::wstring out(static_cast<size_t>(needed), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), out.data(), needed);
    return out;
}

std::string ModuleBaseNameUtf8() {
    std::wstring buffer(32768, L'\0');
    DWORD len = GetModuleFileNameW(g_selfModule, buffer.data(), static_cast<DWORD>(buffer.size()));
    if (len == 0) return std::string();
    buffer.resize(len);
    size_t slash = buffer.find_last_of(L"\\/");
    std::wstring name = (slash == std::wstring::npos) ? buffer : buffer.substr(slash + 1);
    size_t dot = name.find_last_of(L'.');
    if (dot != std::wstring::npos) name.erase(dot);
    return Utf8FromWide(name);
}