#pragma once
#include <vector>
#include "math3d.h"

struct PlayerState {
    int hp = 0;
    int hpMax = 0;
    int posture = 0;
    int postureMax = 0;
    float hpDamage = 0.0f;
    float postureDamage = 0.0f;
    Vec3 position;
    Vec3 camera;
    Vec3 lockPoint;
};

struct EnemyState {
    int slotId = 0;
    int hp = 0;
    int hpMax = 0;
    int posture = 0;
    int postureMax = 0;
    int poison = 0;
    int poisonMax = 0;
    int fire = 0;
    int fireMax = 0;
    Vec3 position;
};

// Clears the per-frame readable-region cache; call once before the reads of a frame.
void ResetMemoryReadCache();
bool ReadPlayerState(PlayerState& out);
std::vector<EnemyState> ReadEnemyStates();