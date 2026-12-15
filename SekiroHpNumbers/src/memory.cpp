#include "memory.h"
#include <Windows.h>
#include <cstdint>
#include <cstring>
#include <initializer_list>

namespace {

// RVAs from the game module base (verified on Sekiro 1.06).
constexpr uintptr_t RVA_PLAYER_GLOBAL = 0x3D5AAC0;
constexpr uintptr_t RVA_POS_CHAIN_0   = 0x3D94970;
constexpr uintptr_t RVA_CAMERA_CHAIN  = 0x3D91848;
constexpr uintptr_t RVA_MAP_GLOBAL    = 0x3D7A1E0;
constexpr uintptr_t RVA_LOCK_CHAIN_0  = 0x3D92828;

constexpr int AREA_COUNT = 19;
constexpr size_t MAP_AREAS_ARRAY_OFF = 0x518;
constexpr int AREA_MAX_ENTITIES = 4096;

bool IsReadable(uintptr_t address, size_t size) {
    if (address == 0 || size == 0) return false;
    MEMORY_BASIC_INFORMATION info{};
    if (VirtualQuery(reinterpret_cast<const void*>(address), &info, sizeof(info)) == 0) return false;
    if (info.State != MEM_COMMIT) return false;
    DWORD protect = info.Protect & 0xFF;
    if (protect == PAGE_NOACCESS || protect == 0) return false;
    if ((info.Protect & PAGE_GUARD) != 0) return false;
    uintptr_t regionEnd = reinterpret_cast<uintptr_t>(info.BaseAddress) + info.RegionSize;
    uintptr_t end = address + size;
    if (end < address) return false;
    return end <= regionEnd;
}

template <typename T>
bool ReadValue(uintptr_t address, T& value) {
    if (!IsReadable(address, sizeof(T))) return false;
    std::memcpy(&value, reinterpret_cast<const void*>(address), sizeof(T));
    return true;
}

uintptr_t ReadPointer(uintptr_t address) {
    uintptr_t value = 0;
    return ReadValue(address, value) ? value : 0;
}

int ReadInt(uintptr_t address) {
    int value = 0;
    return ReadValue(address, value) ? value : 0;
}

float ReadFloat(uintptr_t address) {
    float value = 0.0f;
    return ReadValue(address, value) ? value : 0.0f;
}

uintptr_t ResolveChain(uintptr_t start, std::initializer_list<uintptr_t> offsets) {
    uintptr_t current = 0;
    for (uintptr_t offset : offsets) {
        uintptr_t next = ReadPointer(current + offset);
        if (next == 0) return 0;
        current = next;
    }
    return current;
}

uintptr_t GameBase() {
    uintptr_t base = reinterpret_cast<uintptr_t>(GetModuleHandleW(nullptr));
    return base ? base : 0x140000000ull;
}

float BaseHpDamageForAttackPower(int attackPower) {
    if (attackPower <= 14) return static_cast<float>((attackPower + 3) * 20);
    if (attackPower <= 27) return 340.0f + static_cast<float>(attackPower - 14) * 8.0f;
    if (attackPower <= 51) return 443.0f + static_cast<float>(attackPower - 27) * 4.0f;
    return 540.0f + static_cast<float>(attackPower - 51) * 0.8f;
}

bool ReadVec3At(uintptr_t vecObject, uintptr_t ox, uintptr_t oy, uintptr_t oz, Vec3& out) {
    if (!vecObject) return false;
    float x = 0.0f, y = 0.0f, z = 0.0f;
    if (!ReadValue(vecObject + ox, x)) return false;
    if (!ReadValue(vecObject + oy, y)) return false;
    if (!ReadValue(vecObject + oz, z)) return false;
    out = {x, y, z};
    return true;
}

} // namespace

bool ReadPlayerState(PlayerState& out) {
    uintptr_t base = GameBase();

    uintptr_t player = ReadPointer(base + RVA_PLAYER_GLOBAL);
    if (!player) return false;
    uintptr_t stats = ReadPointer(player + 0x8);
    if (!stats) return false;

    out.hp = ReadInt(stats + 0x18);
    out.hpMax = ReadInt(stats + 0x1C);
    out.posture = ReadInt(stats + 0x34);
    out.postureMax = ReadInt(stats + 0x38);
    int attackPower = ReadInt(stats + 0x48);
    out.hpDamage = BaseHpDamageForAttackPower(attackPower);
    out.postureDamage = out.hpDamage * 0.375f;

    uintptr_t position = ResolveChain(base, {RVA_POS_CHAIN_0, 0x10, 0x5E8, 0xD8});
    if (position) ReadVec3At(position, 0x40, 0x44, 0x48, out.position);

    uintptr_t camera = ResolveChain(base, {RVA_CAMERA_CHAIN, 0x18});
    if (camera) ReadVec3At(camera, 0x30, 0x34, 0x38, out.camera);

    uintptr_t lockPoint = ResolveChain(base, {
        RVA_LOCK_CHAIN_0, 0x8, 0x0, 0x28, 0x0, 0x28, 0x1FF8, 0x108, 0x60
    });
    if (lockPoint) ReadVec3At(lockPoint, 0x13C, 0x14C, 0x15C, out.lockPoint);

    return true;
}

std::vector<EnemyState> ReadEnemyStates() {
    std::vector<EnemyState> result;
    uintptr_t base = GameBase();
    uintptr_t map = ReadPointer(base + RVA_MAP_GLOBAL);
    if (!map) return result;

    uintptr_t areas = map + MAP_AREAS_ARRAY_OFF;
    for (int areaIndex = 0; areaIndex < AREA_COUNT; ++areaIndex) {
        uintptr_t area = ReadPointer(areas + static_cast<uintptr_t>(areaIndex) * 8);
        if (!area) continue;

        int count = ReadInt(area);
        if (count <= 0) continue;
        if (count > AREA_MAX_ENTITIES) count = AREA_MAX_ENTITIES;
        uintptr_t slots = ReadPointer(area + 0x8);
        if (!slots) continue;

        for (int j = 0; j < count; ++j) {
            uintptr_t entity = ReadPointer(slots + static_cast<uintptr_t>(j) * 0x38);
            if (!entity) continue;

            uintptr_t cors = ReadPointer(entity + 0x98);
            if (!cors) continue;

            uintptr_t modules = ReadPointer(entity + 0x1FF8);
            if (!modules) continue;

            uintptr_t data = ReadPointer(modules + 0x18);
            uintptr_t status = ReadPointer(modules + 0x20);
            if (!data || !status) continue;

            EnemyState enemy;
            enemy.slotId = (areaIndex << 16) | j;
            if (!ReadVec3At(cors, 0xC, 0x1C, 0x2C, enemy.position)) continue;
            enemy.hp = ReadInt(data + 0x130);
            enemy.hpMax = ReadInt(data + 0x134);
            enemy.posture = ReadInt(data + 0x148);
            enemy.postureMax = ReadInt(data + 0x14C);
            enemy.poison = ReadInt(status + 0x10);
            enemy.poisonMax = ReadInt(status + 0x24);
            enemy.fire = ReadInt(status + 0x18);
            enemy.fireMax = ReadInt(status + 0x2C);
            result.push_back(enemy);
        }
    }
    return result;
}