#pragma once
#include <Windows.h>
#include <string>

// Module handle of SekiroHpNumbers.dll, assigned in DllMain.
extern HMODULE g_selfModule;

// Directory containing this DLL, with a trailing backslash.
std::wstring ModuleDirectoryW();

// UTF-8 <-> UTF-16 helpers for paths passed to ImGui / font.txt.
std::string Utf8FromWide(const std::wstring& text);
std::wstring WideFromUtf8(const std::string& text);

// Filename of this DLL without extension, as UTF-8 ("SekiroHpNumbers").
std::string ModuleBaseNameUtf8();