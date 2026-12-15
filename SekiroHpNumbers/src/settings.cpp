#include "settings.h"
#include "paths.h"
#include <Windows.h>
#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>

namespace {

const char* const STYLE_KEYS[STYLE_KEY_COUNT] = {
    "playerHp", "playerHpDmg", "playerHpHeal",
    "playerPost", "playerPostDmg", "playerPostHeal",
    "enemyHp", "enemyHpDmg", "enemyHpHeal",
    "enemyPost", "enemyPostDmg", "enemyPostHeal",
    "enemyPoison", "enemyPoisonDmg", "enemyFire", "enemyFireDmg"
};

const char* const COLOR_KEYS[COLOR_SLOT_COUNT] = {
    "colorHp", "colorHpHeal", "colorPlayerHpDmg", "colorPost",
    "colorPostDmg", "colorPostHeal", "colorPoison", "colorFire"
};

const char* const ANCHOR_KEYS[ANCHOR_SLOT_COUNT] = {
    "anchorPlayerHp", "anchorPlayerPost", "anchorEnemyHp",
    "anchorEnemyPost", "anchorEnemyFire", "anchorEnemyPoison"
};

ImVec4 Rgb(int r, int g, int b) {
    return ImVec4(static_cast<float>(r) / 255.0f, static_cast<float>(g) / 255.0f, static_cast<float>(b) / 255.0f, 1.0f);
}

std::string Trim(const std::string& s) {
    size_t first = s.find_first_not_of(" \t\r\n");
    if (first == std::string::npos) return std::string();
    size_t last = s.find_last_not_of(" \t\r\n");
    return s.substr(first, last - first + 1);
}

float ClampF(float v, float lo, float hi) {
    if (v < lo) return lo;
    if (v > hi) return hi;
    return v;
}

void ApplyLongText(const std::string& value, float& out, float lo, float hi) {
    float parsed = static_cast<float>(atof(value.c_str()));
    if (parsed == 0.0f) return;
    out = ClampF(parsed, lo, hi);
}

void ApplyColor(const std::string& value, ImVec4& out) {
    int r = 0, g = 0, b = 0;
    if (sscanf_s(value.c_str(), "%d,%d,%d", &r, &g, &b) == 3) {
        out = Rgb(std::clamp(r, 0, 255), std::clamp(g, 0, 255), std::clamp(b, 0, 255));
    }
}

void ApplyAnchor(const std::string& value, ImVec2& out) {
    float x = 0.0f, y = 0.0f;
    if (sscanf_s(value.c_str(), "%f,%f", &x, &y) == 2) {
        out.x = ClampF(x, 0.0f, 1.0f);
        out.y = ClampF(y, 0.0f, 1.0f);
    }
}

void ApplyLine(const std::string& key, const std::string& value) {
    Settings& s = GetSettings();

    for (int i = 0; i < STYLE_KEY_COUNT; ++i) {
        if (key == STYLE_KEYS[i]) {
            int parsed = atoi(value.c_str());
            if (parsed >= 0 && parsed < STYLE_COUNT) s.styles[i] = static_cast<NumberStyle>(parsed);
            return;
        }
    }
    for (int i = 0; i < COLOR_SLOT_COUNT; ++i) {
        if (key == COLOR_KEYS[i]) {
            ApplyColor(value, s.colors[i]);
            return;
        }
    }
    for (int i = 0; i < ANCHOR_SLOT_COUNT; ++i) {
        if (key == ANCHOR_KEYS[i]) {
            ApplyAnchor(value, s.anchors[i]);
            return;
        }
    }

    if (key == "language") s.language = (atoi(value.c_str()) == 1) ? 1 : 0;
    else if (key == "numberScale") ApplyLongText(value, s.numberScale, 0.3f, 3.0f);
    else if (key == "uiScale") ApplyLongText(value, s.uiScale, 0.3f, 3.0f);
}

const char* T(const char* cn, const char* en) {
    return GetSettings().language == 0 ? cn : en;
}

} // namespace

Settings::Settings() {
    styles.fill(STYLE_PLAIN);
    colors = {
        Rgb(0xFF, 0x00, 0x00),
        Rgb(0x00, 0xFF, 0x00),
        Rgb(0xB3, 0x24, 0x28),
        Rgb(0xFF, 0xCC, 0x00),
        Rgb(0xFF, 0xA5, 0x00),
        Rgb(0x3C, 0xB3, 0x71),
        Rgb(0x30, 0x4B, 0x26),
        Rgb(0xFF, 0x7F, 0x49),
    };
    anchors = {
        ImVec2(0.25f, 0.92f),
        ImVec2(0.50f, 0.92f),
        ImVec2(0.25f, 0.05f),
        ImVec2(0.50f, 0.05f),
        ImVec2(0.75f, 0.05f),
        ImVec2(0.75f, 0.08f),
    };
}

Settings& GetSettings() {
    static Settings instance;
    return instance;
}

void LoadSettings() {
    std::wstring path = ModuleDirectoryW() + L"config.txt";
    FILE* file = nullptr;
    if (_wfopen_s(&file, path.c_str(), L"r") == 0 && file) {
        char line[512];
        while (fgets(line, sizeof(line), file)) {
            std::string text = Trim(line);
            if (text.empty() || text[0] == '#' || text[0] == '[') continue;
            size_t eq = text.find('=');
            if (eq == std::string::npos) eq = text.find(':');
            if (eq == std::string::npos) continue;
            std::string key = Trim(text.substr(0, eq));
            std::string value = Trim(text.substr(eq + 1));
            ApplyLine(key, value);
        }
        fclose(file);
    }
    SaveSettings();
}

void SaveSettings() {
    Settings& s = GetSettings();
    std::wstring path = ModuleDirectoryW() + L"config.txt";
    FILE* file = nullptr;
    if (_wfopen_s(&file, path.c_str(), L"w") == 0 && file) {
        fprintf(file, "# SekiroHpNumbers config (key=value)\n\n[display]\n");
        for (int i = 0; i < STYLE_KEY_COUNT; ++i) {
            fprintf(file, "%s=%d\n", STYLE_KEYS[i], static_cast<int>(s.styles[i]));
        }
        fprintf(file, "\n[ui]\n");
        fprintf(file, "language=%d\n", s.language);
        fprintf(file, "numberScale=%.2f\n", s.numberScale);
        fprintf(file, "uiScale=%.2f\n", s.uiScale);
        fprintf(file, "\n[colors]\n");
        for (int i = 0; i < COLOR_SLOT_COUNT; ++i) {
            const ImVec4& c = s.colors[i];
            fprintf(file, "%s=%d,%d,%d\n", COLOR_KEYS[i],
                static_cast<int>(c.x * 255.0f + 0.5f),
                static_cast<int>(c.y * 255.0f + 0.5f),
                static_cast<int>(c.z * 255.0f + 0.5f));
        }
        fprintf(file, "\n[layout]\n");
        for (int i = 0; i < ANCHOR_SLOT_COUNT; ++i) {
            fprintf(file, "%s=%.4f,%.4f\n", ANCHOR_KEYS[i], s.anchors[i].x, s.anchors[i].y);
        }
        fclose(file);
    }
    s.windowOpen = false;
}

void ResetAnchors() {
    Settings& s = GetSettings();
    s.anchors = {
        ImVec2(0.25f, 0.92f),
        ImVec2(0.50f, 0.92f),
        ImVec2(0.25f, 0.05f),
        ImVec2(0.50f, 0.05f),
        ImVec2(0.75f, 0.05f),
        ImVec2(0.75f, 0.08f),
    };
}

void UpdateSettingsWindow() {
    Settings& s = GetSettings();
    ImGuiIO& io = ImGui::GetIO();
    static bool focusNext = false;

    if (ImGui::IsKeyPressed(VK_F9, false)) {
        if (s.windowOpen) {
            SaveSettings();
        } else {
            s.windowOpen = true;
            focusNext = true;
        }
    }

    if (!s.windowOpen) {
        io.MouseDrawCursor = false;
        return;
    }

    io.MouseDrawCursor = true;
    ClipCursor(nullptr);

    static const char* const FORMATS_CN[] = {
        "简单数值", "数值/上限", "倍数", "倍数/上限倍数", "百分比", "百分比(精确)", "不显示"
    };
    static const char* const FORMATS_EN[] = {
        "simple", "simple/max", "coeff", "coeff/coeff", "per cent", "per cent precise", "none"
    };
    const char* const* formats = (s.language == 0) ? FORMATS_CN : FORMATS_EN;

    if (focusNext) {
        ImGui::SetNextWindowFocus();
        focusNext = false;
    }

    bool closeRequested = false;
    ImGui::Begin(T("数字血量设置", "SekiroHpNumbers Settings"));
    ImGui::SetWindowFontScale(s.uiScale);
    ImGui::TextColored(ImVec4(0.60f, 0.80f, 1.00f, 1.00f),
        "%s", T("按 F9 关闭（或点击保存）", "Press F9 to close (or click Save)"));
    ImGui::TextColored(ImVec4(0.60f, 0.80f, 1.00f, 1.00f),
        "%s", T("拖动画面上的青色圆圈可调整数字位置", "Drag the cyan circles to move the numbers"));

    ImGui::Separator();

    int lang = s.language;
    const char* langItems[] = { "中文", "English" };
    if (ImGui::Combo(T("语言", "Language"), &lang, langItems, 2)) {
        s.language = (lang == 1) ? 1 : 0;
    }

    if (ImGui::CollapsingHeader(T("字号调节", "Font Size"))) {
        ImGui::SliderFloat(T("游戏内数字字号", "In-game number size"), &s.numberScale, 0.5f, 2.0f, "%.2fx");
        ImGui::SliderFloat(T("配置窗口字号", "Config window size"), &s.uiScale, 0.5f, 2.0f, "%.2fx");
    }

    if (ImGui::CollapsingHeader(T("颜色调节", "Colors"))) {
        ImGui::ColorEdit3(T("血量", "Health"), &s.colors[COLOR_HP].x);
        ImGui::ColorEdit3(T("回血", "Heal"), &s.colors[COLOR_HP_HEAL].x);
        ImGui::ColorEdit3(T("玩家掉血", "Player HP damage"), &s.colors[COLOR_PLAYER_HP_DMG].x);
        ImGui::ColorEdit3(T("架势", "Posture"), &s.colors[COLOR_POST].x);
        ImGui::ColorEdit3(T("架势受损", "Posture damage"), &s.colors[COLOR_POST_DMG].x);
        ImGui::ColorEdit3(T("架势回复", "Posture heal"), &s.colors[COLOR_POST_HEAL].x);
        ImGui::ColorEdit3(T("中毒", "Poison"), &s.colors[COLOR_POISON].x);
        ImGui::ColorEdit3(T("燃烧", "Fire"), &s.colors[COLOR_FIRE].x);
    }

    if (ImGui::CollapsingHeader(T("显示格式", "Display Formats"))) {
        auto styleCombo = [&](const char* label, StyleKey key) {
            int current = static_cast<int>(s.styles[key]);
            if (ImGui::Combo(label, &current, formats, STYLE_COUNT)) {
                s.styles[key] = static_cast<NumberStyle>(current);
            }
        };
        styleCombo(T("玩家血量", "Player HP"), STYLE_PLAYER_HP);
        styleCombo(T("玩家血量·伤害", "Player HP damage"), STYLE_PLAYER_HP_DMG);
        styleCombo(T("玩家血量·回复", "Player HP heal"), STYLE_PLAYER_HP_HEAL);
        styleCombo(T("玩家架势", "Player posture"), STYLE_PLAYER_POST);
        styleCombo(T("玩家架势·伤害", "Player posture damage"), STYLE_PLAYER_POST_DMG);
        styleCombo(T("玩家架势·回复", "Player posture heal"), STYLE_PLAYER_POST_HEAL);
        styleCombo(T("敌人血量", "Enemy HP"), STYLE_ENEMY_HP);
        styleCombo(T("敌人血量·伤害", "Enemy HP damage"), STYLE_ENEMY_HP_DMG);
        styleCombo(T("敌人血量·回复", "Enemy HP heal"), STYLE_ENEMY_HP_HEAL);
        styleCombo(T("敌人架势", "Enemy posture"), STYLE_ENEMY_POST);
        styleCombo(T("敌人架势·伤害", "Enemy posture damage"), STYLE_ENEMY_POST_DMG);
        styleCombo(T("敌人架势·回复", "Enemy posture heal"), STYLE_ENEMY_POST_HEAL);
        styleCombo(T("敌人中毒", "Enemy poison"), STYLE_ENEMY_POISON);
        styleCombo(T("敌人中毒·伤害", "Enemy poison damage"), STYLE_ENEMY_POISON_DMG);
        styleCombo(T("敌人燃烧", "Enemy fire"), STYLE_ENEMY_FIRE);
        styleCombo(T("敌人燃烧·伤害", "Enemy fire damage"), STYLE_ENEMY_FIRE_DMG);
    }

    if (ImGui::CollapsingHeader(T("诊断", "Diagnostics"))) {
        ImGui::Text("MousePos: %.0f, %.0f", io.MousePos.x, io.MousePos.y);
        ImGui::Text("MouseDown: %d %d %d", static_cast<int>(io.MouseDown[0]), static_cast<int>(io.MouseDown[1]), static_cast<int>(io.MouseDown[2]));
        ImGui::Text("Capture: %s", GetCapture() ? "yes" : "none");
        ImGui::Text("Frame: %d", ImGui::GetFrameCount());
    }

    if (ImGui::Button(T("保存", "Save"))) closeRequested = true;
    ImGui::SameLine();
    if (ImGui::Button(T("恢复默认位置", "Reset positions"))) ResetAnchors();
    ImGui::End();

    if (closeRequested) SaveSettings();
}