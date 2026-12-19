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

// Address probing. SEH alone survives a bad pointer, but every caught access
// violation reaches vectored exception handlers first, so the coop mod's crash
// monitor logged the HP mod as "CRASH?" noise while the world was loading.
// Validate the address with VirtualQuery before touching it; SEH stays as a
// last-resort safety net for races and drops the cache entry on a fault.
//
// VirtualQuery verdicts are cached per 64 KB bucket in a persistent 4-way set
// associative table, so a read costs a hash and a few comparisons. A per-frame
// 128-entry list thrashed as soon as a loaded map touched more regions than
// that and fell back to VirtualQuery on nearly every read (host dropped to
// ~22 fps); this table must stay across frames to actually amortize queries.
constexpr uintptr_t MIN_USER_ADDRESS = 0x10000;
constexpr uintptr_t MAX_USER_ADDRESS = 0x7FFFFFFEFFFFull;
constexpr size_t CACHE_SET_BITS = 12;
constexpr size_t CACHE_SETS = size_t{1} << CACHE_SET_BITS;
constexpr size_t CACHE_WAYS = 4;
constexpr uintptr_t CACHE_FILL_LIMIT = 64;

struct CachedRegion {
    uintptr_t tag;    // address >> 16 of the 64 KB bucket; 0 = empty
    uintptr_t begin;
    uintptr_t end;
};

CachedRegion g_regionCache[CACHE_SETS][CACHE_WAYS];
size_t g_regionCacheNext[CACHE_SETS];

size_t CacheSetFor(uintptr_t tag) {
    return static_cast<size_t>((tag * 0x9E3779B97F4A7C15ull) >> (64 - CACHE_SET_BITS));
}

bool TryCacheReadable(uintptr_t address, uintptr_t end) {
    const uintptr_t tag = address >> 16;
    const CachedRegion* set = g_regionCache[CacheSetFor(tag)];
    for (size_t way = 0; way < CACHE_WAYS; ++way) {
        const CachedRegion& region = set[way];
        if (region.tag == tag && address >= region.begin && end <= region.end) return true;
    }
    return false;
}

void CacheReadableRegion(uintptr_t begin, uintptr_t end, uintptr_t focus) {
    uintptr_t firstBucket = begin >> 16;
    uintptr_t lastBucket = (end - 1) >> 16;
    if (lastBucket - firstBucket + 1 > CACHE_FILL_LIMIT) {
        // Huge region (often a free gap): cache around the bucket we were asked
        // about instead of flooding the table; other buckets get cached on demand.
        const uintptr_t focusBucket = focus >> 16;
        firstBucket = focusBucket > 16 ? focusBucket - 16 : firstBucket;
        const uintptr_t cappedEnd = firstBucket + CACHE_FILL_LIMIT - 1;
        if (cappedEnd < lastBucket) lastBucket = cappedEnd;
    }
    for (uintptr_t tag = firstBucket; tag <= lastBucket; ++tag) {
        const size_t setIndex = CacheSetFor(tag);
        CachedRegion* set = g_regionCache[setIndex];
        bool stored = false;
        for (size_t way = 0; way < CACHE_WAYS; ++way) {
            if (set[way].tag == tag) {
                set[way].begin = begin;
                set[way].end = end;
                stored = true;
                break;
            }
        }
        if (!stored) {
            CachedRegion& slot = set[g_regionCacheNext[setIndex]];
            g_regionCacheNext[setIndex] = (g_regionCacheNext[setIndex] + 1) % CACHE_WAYS;
            slot.tag = tag;
            slot.begin = begin;
            slot.end = end;
        }
    }
}

void InvalidateReadableRegion(uintptr_t address, size_t size) {
    // A validated read faulted anyway (the page was freed/unmapped since the
    // query). Drop the whole cached region so the next read re-queries it.
    uintptr_t begin = address;
    uintptr_t end = address + size;
    const uintptr_t faultTag = address >> 16;
    const CachedRegion* set = g_regionCache[CacheSetFor(faultTag)];
    for (size_t way = 0; way < CACHE_WAYS; ++way) {
        if (set[way].tag == faultTag) {
            begin = set[way].begin;
            end = set[way].end;
            break;
        }
    }
    uintptr_t firstBucket = begin >> 16;
    uintptr_t lastBucket = (end - 1) >> 16;
    if (lastBucket - firstBucket + 1 > CACHE_FILL_LIMIT) {
        firstBucket = faultTag;
        lastBucket = faultTag;
    }
    for (uintptr_t tag = firstBucket; tag <= lastBucket; ++tag) {
        CachedRegion* target = g_regionCache[CacheSetFor(tag)];
        for (size_t way = 0; way < CACHE_WAYS; ++way) {
            if (target[way].tag == tag) target[way].tag = 0;
        }
    }
}

bool IsReadableProtection(DWORD protect) {
    if ((protect & PAGE_GUARD) != 0) return false;
    return (protect & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY |
                       PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY)) != 0;
}

bool IsRangeReadable(uintptr_t address, size_t size) {
    if (size == 0) return true;
    if (address < MIN_USER_ADDRESS) return false;
    if (address > MAX_USER_ADDRESS || size - 1 > MAX_USER_ADDRESS - address) return false;
    const uintptr_t end = address + size;
    if (TryCacheReadable(address, end)) return true;

    bool allReadable = true;
    uintptr_t cursor = address;
    while (cursor < end) {
        MEMORY_BASIC_INFORMATION info{};
        if (VirtualQuery(reinterpret_cast<LPCVOID>(cursor), &info, sizeof(info)) == 0) return false;
        const uintptr_t regionBegin = reinterpret_cast<uintptr_t>(info.BaseAddress);
        const uintptr_t regionEnd = regionBegin + info.RegionSize;
        if (regionEnd <= cursor) return false;
        const bool readable = info.State == MEM_COMMIT && IsReadableProtection(info.Protect);
        if (readable) {
            CacheReadableRegion(regionBegin, regionEnd, cursor);
        } else {
            allReadable = false;
        }
        cursor = regionEnd;
    }
    return allReadable;
}

__declspec(noinline) bool SafeCopyMemory(void* destination, const void* source, size_t size) {
    __try {
        std::memcpy(destination, source, size);
        return true;
    } __except (GetExceptionCode() == EXCEPTION_ACCESS_VIOLATION
                    ? EXCEPTION_EXECUTE_HANDLER
                    : EXCEPTION_CONTINUE_SEARCH) {
        InvalidateReadableRegion(reinterpret_cast<uintptr_t>(source), size);
        return false;
    }
}

template <typename T>
bool ReadValue(uintptr_t address, T& value) {
    if (address == 0) return false;
    if (!IsRangeReadable(address, sizeof(T))) return false;
    return SafeCopyMemory(&value, reinterpret_cast<const void*>(address), sizeof(T));
}

uintptr_t ReadPointer(uintptr_t address) {
    uintptr_t value = 0;
    return ReadValue(address, value) ? value : 0;
}

int ReadInt(uintptr_t address) {
    int value = 0;
    return ReadValue(address, value) ? value : 0;
}

uintptr_t ResolveChain(std::initializer_list<uintptr_t> offsets) {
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

    uintptr_t position = ResolveChain({base + RVA_POS_CHAIN_0, 0x10, 0x5E8, 0xD8});
    if (position) ReadVec3At(position, 0x40, 0x44, 0x48, out.position);

    uintptr_t camera = ResolveChain({base + RVA_CAMERA_CHAIN, 0x18});
    if (camera) ReadVec3At(camera, 0x30, 0x34, 0x38, out.camera);

    uintptr_t lockPoint = ResolveChain({
        base + RVA_LOCK_CHAIN_0, 0x8, 0x0, 0x28, 0x0, 0x28, 0x1FF8, 0x108, 0x60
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