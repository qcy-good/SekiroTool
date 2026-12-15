#include "font_picker.h"
#include "paths.h"
#include "imgui.h"
#include <Windows.h>
#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>

namespace {

const char* const CN_FONT_NAME = "中文黑体.ttf";

std::string Trim(const std::string& s) {
    size_t first = s.find_first_not_of(" \t\r\n");
    if (first == std::string::npos) return std::string();
    size_t last = s.find_last_not_of(" \t\r\n");
    return s.substr(first, last - first + 1);
}

bool ContainsFont(const std::vector<std::string>& fonts, const std::string& name) {
    for (const auto& font : fonts) {
        if (_stricmp(font.c_str(), name.c_str()) == 0) return true;
    }
    return false;
}

std::vector<std::string> ListFonts(const std::wstring& dir) {
    std::vector<std::string> names;
    const wchar_t* patterns[] = { L"*.ttf", L"*.otf" };
    for (const wchar_t* pattern : patterns) {
        WIN32_FIND_DATAW data{};
        HANDLE handle = FindFirstFileW((dir + pattern).c_str(), &data);
        if (handle == INVALID_HANDLE_VALUE) continue;
        do {
            if (data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) continue;
            std::string name = Utf8FromWide(data.cFileName);
            if (std::find_if(names.begin(), names.end(), [&](const std::string& existing) {
                    return _stricmp(existing.c_str(), name.c_str()) == 0;
                }) == names.end()) {
                names.push_back(name);
            }
        } while (FindNextFileW(handle, &data));
        FindClose(handle);
    }
    std::sort(names.begin(), names.end(), [](const std::string& a, const std::string& b) {
        return _stricmp(a.c_str(), b.c_str()) < 0;
    });
    return names;
}

void ReadFontOverride(const std::wstring& dir, std::string& mainLine, std::string& cjkLine) {
    mainLine.clear();
    cjkLine.clear();
    FILE* file = nullptr;
    if (_wfopen_s(&file, (dir + L"font.txt").c_str(), L"rb") != 0 || !file) return;
    std::string content;
    char buffer[512];
    size_t got = 0;
    while ((got = fread(buffer, 1, sizeof(buffer), file)) > 0) {
        content.append(buffer, got);
    }
    fclose(file);
    if (content.size() >= 3 &&
        static_cast<unsigned char>(content[0]) == 0xEF &&
        static_cast<unsigned char>(content[1]) == 0xBB &&
        static_cast<unsigned char>(content[2]) == 0xBF) {
        content.erase(0, 3);
    }

    size_t pos = 0;
    int lineIndex = 0;
    while (pos <= content.size() && lineIndex < 2) {
        size_t eol = content.find('\n', pos);
        std::string line = (eol == std::string::npos) ? content.substr(pos) : content.substr(pos, eol - pos);
        if (lineIndex == 0) mainLine = Trim(line);
        else cjkLine = Trim(line);
        ++lineIndex;
        if (eol == std::string::npos) break;
        pos = eol + 1;
    }
}

void FreeFontData(void* data) {
    std::free(data);
}

bool AddFontFileW(const std::wstring& path, float pixelSize, bool merge, const ImWchar* ranges) {
    FILE* file = nullptr;
    if (_wfopen_s(&file, path.c_str(), L"rb") != 0 || !file) return false;
    _fseeki64(file, 0, SEEK_END);
    long long size = _ftelli64(file);
    _fseeki64(file, 0, SEEK_SET);
    if (size <= 0 || size > 128LL * 1024 * 1024) {
        fclose(file);
        return false;
    }
    void* data = std::malloc(static_cast<size_t>(size));
    if (!data) {
        fclose(file);
        return false;
    }
    if (fread(data, 1, static_cast<size_t>(size), file) != static_cast<size_t>(size)) {
        FreeFontData(data);
        fclose(file);
        return false;
    }
    fclose(file);

    ImFontConfig config;
    config.FontDataOwnedByAtlas = true;
    config.MergeMode = merge;
    ImFont* font = ImGui::GetIO().Fonts->AddFontFromMemoryTTF(
        data, static_cast<int>(size), pixelSize, &config, ranges);
    if (!font) {
        FreeFontData(data);
        return false;
    }
    return true;
}

} // namespace

FontChoice ChooseFonts(const std::wstring& directory, const std::string& dllBase, const std::string& legacyBase) {
    FontChoice choice;
    std::vector<std::string> fonts = ListFonts(directory);

    std::string overrideMain;
    std::string overrideCjk;
    ReadFontOverride(directory, overrideMain, overrideCjk);
    if (!overrideMain.empty() && !ContainsFont(fonts, overrideMain)) overrideMain.clear();

    auto tryName = [&](const std::string& stem) -> std::string {
        std::string ttf = stem + ".ttf";
        if (ContainsFont(fonts, ttf)) return ttf;
        std::string otf = stem + ".otf";
        if (ContainsFont(fonts, otf)) return otf;
        return std::string();
    };

    if (!overrideMain.empty()) {
        choice.mainFont = overrideMain;
    } else if (!tryName(dllBase).empty()) {
        choice.mainFont = tryName(dllBase);
    } else if (!legacyBase.empty() && !tryName(legacyBase).empty()) {
        choice.mainFont = tryName(legacyBase);
    } else if (fonts.size() == 1) {
        choice.mainFont = fonts[0];
    } else if (ContainsFont(fonts, CN_FONT_NAME)) {
        choice.mainFont = CN_FONT_NAME;
    } else if (!fonts.empty()) {
        choice.mainFont = fonts[0];
    }

    if (overrideCjk == "-") {
        choice.cjkFont.clear();
    } else if (!overrideCjk.empty()) {
        if (ContainsFont(fonts, overrideCjk)) choice.cjkFont = overrideCjk;
        else if (ContainsFont(fonts, CN_FONT_NAME)) choice.cjkFont = CN_FONT_NAME;
    } else if (choice.mainFont != CN_FONT_NAME && ContainsFont(fonts, CN_FONT_NAME)) {
        choice.cjkFont = CN_FONT_NAME;
    }

    if (_stricmp(choice.cjkFont.c_str(), choice.mainFont.c_str()) == 0) {
        choice.cjkFont.clear();
    }
    return choice;
}

void InitializeImGuiFonts(float screenWidth, float screenHeight) {
    ImGuiIO& io = ImGui::GetIO();
    const ImWchar* ranges = io.Fonts->GetGlyphRangesChineseSimplifiedCommon();

    float pixelSize = std::min(screenWidth / 75.0f, screenHeight / 40.0f);
    if (pixelSize < 8.0f) pixelSize = 18.0f;

    std::wstring dir = ModuleDirectoryW();
    FontChoice choice = ChooseFonts(dir, ModuleBaseNameUtf8(), "NumbersMod");

    bool mainLoaded = false;
    if (!choice.mainFont.empty()) {
        mainLoaded = AddFontFileW(dir + WideFromUtf8(choice.mainFont), pixelSize, false, ranges);
    }
    if (mainLoaded && !choice.cjkFont.empty()) {
        AddFontFileW(dir + WideFromUtf8(choice.cjkFont), pixelSize, true, ranges);
    }
    if (!mainLoaded) {
        io.Fonts->AddFontDefault();
    }
}