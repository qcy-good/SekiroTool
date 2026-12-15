#pragma once
#include <string>

struct FontChoice {
    std::string mainFont;
    std::string cjkFont;
};

// Pick font files from the DLL directory (one level only, subdirectories ignored).
FontChoice ChooseFonts(const std::wstring& directory, const std::string& dllBase, const std::string& legacyBase);

// Create the ImGui font atlas from the DLL directory.
void InitializeImGuiFonts(float screenWidth, float screenHeight);