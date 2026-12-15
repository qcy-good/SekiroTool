#pragma once
#include <array>
#include "imgui.h"

enum NumberStyle {
    STYLE_PLAIN = 0,
    STYLE_PLAIN_MAX = 1,
    STYLE_MULTIPLIER = 2,
    STYLE_MULTIPLIER_PAIR = 3,
    STYLE_PERCENT = 4,
    STYLE_PERCENT_PRECISE = 5,
    STYLE_HIDDEN = 6,
    STYLE_COUNT = 7
};

enum StyleKey {
    STYLE_PLAYER_HP = 0,
    STYLE_PLAYER_HP_DMG,
    STYLE_PLAYER_HP_HEAL,
    STYLE_PLAYER_POST,
    STYLE_PLAYER_POST_DMG,
    STYLE_PLAYER_POST_HEAL,
    STYLE_ENEMY_HP,
    STYLE_ENEMY_HP_DMG,
    STYLE_ENEMY_HP_HEAL,
    STYLE_ENEMY_POST,
    STYLE_ENEMY_POST_DMG,
    STYLE_ENEMY_POST_HEAL,
    STYLE_ENEMY_POISON,
    STYLE_ENEMY_POISON_DMG,
    STYLE_ENEMY_FIRE,
    STYLE_ENEMY_FIRE_DMG,
    STYLE_KEY_COUNT
};

enum ColorSlot {
    COLOR_HP = 0,
    COLOR_HP_HEAL,
    COLOR_PLAYER_HP_DMG,
    COLOR_POST,
    COLOR_POST_DMG,
    COLOR_POST_HEAL,
    COLOR_POISON,
    COLOR_FIRE,
    COLOR_SLOT_COUNT
};

enum AnchorSlot {
    ANCHOR_PLAYER_HP = 0,
    ANCHOR_PLAYER_POST,
    ANCHOR_ENEMY_HP,
    ANCHOR_ENEMY_POST,
    ANCHOR_ENEMY_FIRE,
    ANCHOR_ENEMY_POISON,
    ANCHOR_SLOT_COUNT
};

struct Settings {
    std::array<NumberStyle, STYLE_KEY_COUNT> styles;
    int language = 0; // 0 = 中文, 1 = English
    float numberScale = 1.0f;
    float uiScale = 1.0f;
    std::array<ImVec4, COLOR_SLOT_COUNT> colors;
    std::array<ImVec2, ANCHOR_SLOT_COUNT> anchors;
    bool windowOpen = false;

    Settings();
};

Settings& GetSettings();

void LoadSettings();
void SaveSettings();
void ResetAnchors();
void UpdateSettingsWindow();