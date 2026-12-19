#include "overlay.h"
#include "settings.h"
#include "memory.h"
#include "math3d.h"
#include "imgui.h"
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <string>
#include <vector>

namespace {

struct FloatingText {
    ImVec4 color;
    float x = 0.0f;
    float y = 0.0f;
    float age = 0.0f;
    int value = 0;
    int valueMax = 0;
    float referenceDamage = 0.0f;
    NumberStyle style = STYLE_PLAIN;
};

std::vector<FloatingText> g_floating;

std::string FormatNumber(int current, int maximum, float referenceDamage, NumberStyle style) {
    char buffer[48] = {};
    switch (style) {
    case STYLE_PLAIN:
        return std::to_string(current);
    case STYLE_PLAIN_MAX:
        return std::to_string(current) + "/" + std::to_string(maximum);
    case STYLE_MULTIPLIER: {
        float ref = std::max(20.0f, referenceDamage);
        snprintf(buffer, sizeof(buffer), "%.2fx", static_cast<float>(current) / ref);
        return buffer;
    }
    case STYLE_MULTIPLIER_PAIR: {
        float ref = std::max(20.0f, referenceDamage);
        snprintf(buffer, sizeof(buffer), "%.2fx/%.2fx",
            static_cast<float>(current) / ref, static_cast<float>(maximum) / ref);
        return buffer;
    }
    case STYLE_PERCENT: {
        int maxValue = std::max(1, maximum);
        return std::to_string(current * 100 / maxValue) + "%";
    }
    case STYLE_PERCENT_PRECISE: {
        int maxValue = std::max(1, maximum);
        snprintf(buffer, sizeof(buffer), "%.1f%%", static_cast<float>(current) * 100.0f / static_cast<float>(maxValue));
        return buffer;
    }
    case STYLE_HIDDEN:
    default:
        return std::string();
    }
}

void DrawCentered(float relX, float relY, const std::string& text, const ImVec4& color, const ImVec2& screenSize) {
    if (text.empty()) return;
    ImVec2 textSize = ImGui::CalcTextSize(text.c_str());
    ImGui::SetCursorPos(ImVec2(screenSize.x * relX - textSize.x * 0.5f, screenSize.y * relY - textSize.y * 0.5f));
    ImGui::TextColored(color, "%s", text.c_str());
}

bool ProjectWorldToScreen(const Vec3& world, const PlayerState& player, float& outX, float& outY) {
    Vec3 cameraRelative = player.camera;
    cameraRelative.y *= 1.95f;
    cameraRelative = RotateY(cameraRelative, -55.15f / 57.2956f) * 2.0f;
    if (Length(cameraRelative) < 1.0e-5f) return false;

    Vec3 cameraGlobal = player.position + cameraRelative;
    Vec3 relative = world - cameraGlobal;

    Vec3 zAxis = Normalized(-cameraRelative);
    Vec3 xAxis = Normalized(Cross(Vec3{0.0f, 1.0f, 0.0f}, zAxis));
    Vec3 yAxis = Normalized(Cross(zAxis, xAxis));
    Vec3 view{Dot(relative, xAxis), Dot(relative, yAxis), Dot(relative, zAxis)};

    if (view.z < 1.0f || view.z > 1000.0f) return false;

    const float fovX = 1.347f;
    const float fovY = 1.0f;
    float projectedX = view.x / std::tan(fovX * 0.5f) / view.z;
    float projectedY = view.y / std::tan(fovY * 0.5f) / view.z;
    outX = (projectedX + 1.0f) * 0.5f;
    outY = (-projectedY + 1.0f) * 0.5f;
    return true;
}

void SpawnWorldText(const Vec3& worldPos, float offsetX, float offsetY, const PlayerState& player,
    int value, int valueMax, float referenceDamage, StyleKey styleKey, ColorSlot colorSlot) {
    const Settings& s = GetSettings();
    if (s.styles[styleKey] == STYLE_HIDDEN) return;
    float sx = 0.0f, sy = 0.0f;
    if (!ProjectWorldToScreen(worldPos, player, sx, sy)) return;

    FloatingText text;
    text.color = s.colors[colorSlot];
    text.x = sx + offsetX;
    text.y = sy + offsetY;
    text.value = value;
    text.valueMax = valueMax;
    text.referenceDamage = referenceDamage;
    text.style = s.styles[styleKey];
    g_floating.push_back(text);
}

void SpawnAnchorText(float relX, float relY, int value, int valueMax, float referenceDamage,
    StyleKey styleKey, ColorSlot colorSlot) {
    const Settings& s = GetSettings();
    if (s.styles[styleKey] == STYLE_HIDDEN) return;
    FloatingText text;
    text.color = s.colors[colorSlot];
    text.x = relX;
    text.y = relY;
    text.value = value;
    text.valueMax = valueMax;
    text.referenceDamage = referenceDamage;
    text.style = s.styles[styleKey];
    g_floating.push_back(text);
}

void CompareEnemyStates(const EnemyState& previous, const EnemyState& current, const PlayerState& player) {
    int delta = 0;

    if ((delta = current.hp - previous.hp) != 0) {
        bool damaged = delta < 0;
        SpawnWorldText(current.position, -0.02f, 0.0f, player,
            std::abs(delta), current.hpMax, player.hpDamage,
            damaged ? STYLE_ENEMY_HP_DMG : STYLE_ENEMY_HP_HEAL,
            damaged ? COLOR_HP : COLOR_HP_HEAL);
    }

    delta = current.posture - previous.posture;
    if (delta != 0 && (delta < 0 || static_cast<float>(delta) > static_cast<float>(current.postureMax) * 0.05f)) {
        bool damaged = delta < 0;
        SpawnWorldText(current.position, 0.02f, 0.0f, player,
            std::abs(delta), current.postureMax, player.postureDamage,
            damaged ? STYLE_ENEMY_POST_DMG : STYLE_ENEMY_POST_HEAL,
            damaged ? COLOR_POST_DMG : COLOR_POST_HEAL);
    }

    if ((delta = current.fire - previous.fire) < 0) {
        SpawnWorldText(current.position, -0.02f, 0.01f, player,
            -delta, current.fireMax, 31.25f,
            STYLE_ENEMY_FIRE_DMG, COLOR_FIRE);
    }
    if ((delta = current.poison - previous.poison) < 0) {
        SpawnWorldText(current.position, 0.02f, 0.01f, player,
            -delta, current.poisonMax, 31.25f,
            STYLE_ENEMY_POISON_DMG, COLOR_POISON);
    }
}

void DrawAnchorHandles(const ImVec2& screenSize) {
    Settings& s = GetSettings();
    ImDrawList* drawList = ImGui::GetForegroundDrawList();
    for (int i = 0; i < ANCHOR_SLOT_COUNT; ++i) {
        ImVec2 point(screenSize.x * s.anchors[i].x, screenSize.y * s.anchors[i].y);

        ImGui::SetCursorScreenPos(ImVec2(point.x - 14.0f, point.y - 14.0f));
        ImGui::PushID(i);
        ImGui::InvisibleButton("##anchor", ImVec2(28.0f, 28.0f));
        bool active = ImGui::IsItemActive();
        bool hovered = ImGui::IsItemHovered();
        ImGui::PopID();

        if (active) {
            ImGui::SetMouseCursor(ImGuiMouseCursor_ResizeAll);
            ImVec2 delta = ImGui::GetIO().MouseDelta;
            s.anchors[i].x = std::clamp(s.anchors[i].x + delta.x / screenSize.x, 0.0f, 1.0f);
            s.anchors[i].y = std::clamp(s.anchors[i].y + delta.y / screenSize.y, 0.0f, 1.0f);
            point = ImVec2(screenSize.x * s.anchors[i].x, screenSize.y * s.anchors[i].y);
        }

        ImU32 color = (active || hovered) ? IM_COL32(0, 255, 255, 255) : IM_COL32(0, 190, 230, 190);
        drawList->AddCircle(point, (active || hovered) ? 13.0f : 10.0f, color, 0, 2.0f);
        drawList->AddCircleFilled(point, 2.5f, color);
        if (active) {
            char buffer[32];
            snprintf(buffer, sizeof(buffer), "%.3f, %.3f", s.anchors[i].x, s.anchors[i].y);
            drawList->AddText(ImVec2(point.x + 16.0f, point.y - 8.0f), IM_COL32(0, 255, 255, 255), buffer);
        }
    }
}

void DrawTargetedEnemy(const PlayerState& player, const std::vector<EnemyState>& enemies,
    const ImVec2& screenSize, const Settings& s) {
    if (enemies.empty() || IsZero(player.lockPoint)) return;

    size_t closestIndex = 0;
    float closestDistance = Distance(enemies[0].position, player.lockPoint);
    for (size_t i = 1; i < enemies.size(); ++i) {
        float d = Distance(enemies[i].position, player.lockPoint);
        if (d < closestDistance) {
            closestDistance = d;
            closestIndex = i;
        }
    }
    const EnemyState& target = enemies[closestIndex];

    DrawCentered(s.anchors[ANCHOR_ENEMY_HP].x, s.anchors[ANCHOR_ENEMY_HP].y,
        FormatNumber(target.hp, target.hpMax, player.hpDamage, s.styles[STYLE_ENEMY_HP]),
        s.colors[COLOR_HP], screenSize);
    DrawCentered(s.anchors[ANCHOR_ENEMY_POST].x, s.anchors[ANCHOR_ENEMY_POST].y,
        FormatNumber(target.posture, target.postureMax, player.postureDamage, s.styles[STYLE_ENEMY_POST]),
        s.colors[COLOR_POST], screenSize);
    DrawCentered(s.anchors[ANCHOR_ENEMY_FIRE].x, s.anchors[ANCHOR_ENEMY_FIRE].y,
        FormatNumber(target.fire, target.fireMax, 31.25f, s.styles[STYLE_ENEMY_FIRE]),
        s.colors[COLOR_FIRE], screenSize);
    DrawCentered(s.anchors[ANCHOR_ENEMY_POISON].x, s.anchors[ANCHOR_ENEMY_POISON].y,
        FormatNumber(target.poison, target.poisonMax, 31.25f, s.styles[STYLE_ENEMY_POISON]),
        s.colors[COLOR_POISON], screenSize);
}

} // namespace

void RenderHud(HWND window) {
    Settings& s = GetSettings();
    RECT rect{};
    GetWindowRect(window, &rect);
    float width = static_cast<float>(rect.right - rect.left);
    float height = static_cast<float>(rect.bottom - rect.top);
    ImVec2 screenSize(width, height);

    ImGui::SetNextWindowPos(ImVec2(0.0f, 0.0f));
    ImGui::SetNextWindowSize(screenSize);
    ImGui::Begin("Main", nullptr,
        ImGuiWindowFlags_NoBackground | ImGuiWindowFlags_NoMove | ImGuiWindowFlags_NoDecoration |
        ImGuiWindowFlags_NoBringToFrontOnFocus | ImGuiWindowFlags_NoFocusOnAppearing |
        ImGuiWindowFlags_NoNav);
    ImGui::SetWindowFontScale(s.numberScale);

    PlayerState player;
    ResetMemoryReadCache();
    bool playerOk = ReadPlayerState(player);
    std::vector<EnemyState> enemies = ReadEnemyStates();

    static PlayerState previousPlayer;
    static std::vector<EnemyState> previousEnemies;
    static bool hadPlayer = false;
    static int playerHpRecent = 0;
    static int playerPostRecent = 0;

    if (playerOk) {
        if (hadPlayer) {
            int hpDelta = player.hp - previousPlayer.hp;
            if (hpDelta != 0) {
                bool damaged = hpDelta < 0;
                SpawnAnchorText(
                    s.anchors[ANCHOR_PLAYER_HP].x + 0.05f,
                    s.anchors[ANCHOR_PLAYER_HP].y - 0.07f,
                    std::abs(hpDelta), player.hpMax, player.hpDamage,
                    damaged ? STYLE_PLAYER_HP_DMG : STYLE_PLAYER_HP_HEAL,
                    damaged ? COLOR_PLAYER_HP_DMG : COLOR_HP_HEAL);
                playerHpRecent = 300;
            }

            int postDelta = player.posture - previousPlayer.posture;
            if (postDelta != 0 && std::fabs(static_cast<float>(postDelta)) > static_cast<float>(player.postureMax) * 0.03f) {
                bool damaged = postDelta < 0;
                SpawnAnchorText(
                    s.anchors[ANCHOR_PLAYER_POST].x + 0.05f,
                    s.anchors[ANCHOR_PLAYER_POST].y - 0.07f,
                    std::abs(postDelta), player.postureMax, player.postureDamage,
                    damaged ? STYLE_PLAYER_POST_DMG : STYLE_PLAYER_POST_HEAL,
                    damaged ? COLOR_POST_DMG : COLOR_POST_HEAL);
                playerPostRecent = 300;
            }

            size_t oldIndex = 0;
            size_t newIndex = 0;
            while (oldIndex < previousEnemies.size() && newIndex < enemies.size()) {
                int diff = previousEnemies[oldIndex].slotId - enemies[newIndex].slotId;
                if (diff == 0) {
                    CompareEnemyStates(previousEnemies[oldIndex], enemies[newIndex], player);
                    ++oldIndex;
                    ++newIndex;
                } else if (diff < 0) {
                    ++oldIndex;
                } else {
                    ++newIndex;
                }
            }
        }

        DrawTargetedEnemy(player, enemies, screenSize, s);

        bool showHp = playerHpRecent > 0 || player.hp != player.hpMax;
        if (playerHpRecent > 0) --playerHpRecent;
        if (showHp) {
            DrawCentered(s.anchors[ANCHOR_PLAYER_HP].x, s.anchors[ANCHOR_PLAYER_HP].y,
                FormatNumber(player.hp, player.hpMax, player.hpDamage, s.styles[STYLE_PLAYER_HP]),
                s.colors[COLOR_HP], screenSize);
        }

        bool showPost = playerPostRecent > 0 || player.posture != player.postureMax;
        if (playerPostRecent > 0) --playerPostRecent;
        if (showPost) {
            DrawCentered(s.anchors[ANCHOR_PLAYER_POST].x, s.anchors[ANCHOR_PLAYER_POST].y,
                FormatNumber(player.posture, player.postureMax, player.postureDamage, s.styles[STYLE_PLAYER_POST]),
                s.colors[COLOR_POST], screenSize);
        }

        previousPlayer = player;
        hadPlayer = true;
    } else {
        hadPlayer = false;
        playerHpRecent = 0;
        playerPostRecent = 0;
    }
    previousEnemies = enemies;

    for (FloatingText& text : g_floating) {
        float y = text.y - text.age / 600.0f;
        DrawCentered(text.x, y, FormatNumber(text.value, text.valueMax, text.referenceDamage, text.style),
            text.color, screenSize);
        text.age += 1.0f;
    }
    g_floating.erase(std::remove_if(g_floating.begin(), g_floating.end(), [](const FloatingText& text) {
        return text.age > 60.0f;
    }), g_floating.end());

    if (s.windowOpen) {
        DrawAnchorHandles(screenSize);
    }

    ImGui::End();
}