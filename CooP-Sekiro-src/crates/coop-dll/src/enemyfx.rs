//! Enemy SpEffect diagnostics / client->host sync groundwork (v1.3.7.4).
//!
//! Live 2026-12-17: the client's Shinobi Firecracker on Lady Butterfly (host-owned boss
//! 1000800) did nothing. The boss runs on the host; the client's local copy is a NetAI
//! mirror. TAE/prosthetic effect hits on the client call the game's SpEffect add, but the
//! game's own core add `0x9E9D10` skips effects on enemies this machine does not own
//! (SPEC-NATIVE-SESSION §5 / [VAR]), and no packet carries enemy SpEffects to the host.
//! So the stun never reaches the authoritative boss.
//!
//! v1.3.7.24: both entries are logged (`outer` 0x9E9C00 and `core` 0x9E9D10), the cap
//! is 512 distinct (entry, entity, id, source entity, ret) rows so the bosses' own
//! startup buffs no longer push out a mid-fight firecracker, and each line carries
//! `me <entity>` to see whether the source was our own player.

use std::sync::Mutex;
use std::sync::atomic::{AtomicU32, AtomicUsize, Ordering};

use crate::game;
use crate::hook;
use crate::log;

/// Core SpEffect add (called by `0x9E9C00` and the damage path): bool(chr, id, r8, r9,
/// u8, u8, Vec4*, f32, u8, i32, u8). Prologue bytes from the dump at 0x9E9D10.
const APPLY_CORE_RVA: usize = 0x9E9D10;
const APPLY_CORE_PROLOGUE: [u8; 10] = [0x48, 0x89, 0x6C, 0x24, 0x10, 0x48, 0x89, 0x74, 0x24, 0x18];
/// Outer SpEffect apply `0x9E9C00` (the same prologue speffect.rs checks). Blocking the
/// outer entry too covers animation/TAE callers that might not go through the core add.
const APPLY_OUTER_RVA: usize = 0x9E9C00;
const APPLY_OUTER_PROLOGUE: [u8; 11] = [0x48, 0x8B, 0xC4, 0x48, 0x89, 0x58, 0x08, 0x48, 0x89, 0x68, 0x10];

static CORE_TRAMP: AtomicUsize = AtomicUsize::new(0);
static OUTER_TRAMP: AtomicUsize = AtomicUsize::new(0);

type ApplyCoreFn = extern "C" fn(usize, i32, usize, usize, u8, u8, usize, f32, u8, i32, u8) -> u8;
type ApplyOuterFn = extern "C" fn(usize, i32, usize, u8, u8, *const [f32; 4], f32, u8, i32, u8) -> u8;

static LOGGED: Mutex<Vec<(u8, i32, i32, i32, u8)>> = Mutex::new(Vec::new());
/// v1.3.7.24: 64 filled up in the first minute with the bosses' own scripted buffs
/// (220900, 2002xx, ...), so anything later (a player's firecracker) was dropped.
/// 512 leaves room for the fight; the log line now names the entry (`outer` / `core`)
/// and our own player entity to tell a client's own attempt from the host's.
const MAX_LOGS: usize = 512;
static DEATH_FX_BLOCKED: AtomicU32 = AtomicU32::new(0);
static DEATH_FX_LOGS: AtomicU32 = AtomicU32::new(0);

fn note_effect(via: &str, chr: usize, id: i32, r8: usize, r9: usize, a: u8, b: u8, vec4: usize, f: f32, c: u8, d: i32, e: u8, ret: u8) {
    let Some(entity) = game::Chr(chr).entity_id() else { return };
    if !crate::livesync::is_local_boss_body(entity) {
        return;
    }
    let src = if r9 >= 0x10000 { game::Chr(r9).entity_id().unwrap_or(-1) } else { -1 };
    let code: u8 = if via == "outer" { 1 } else { 0 };
    let Ok(mut seen) = LOGGED.try_lock() else { return };
    let key = (code, entity, id, src, ret);
    if seen.iter().any(|&k| k == key) {
        return;
    }
    if seen.len() >= MAX_LOGS {
        return;
    }
    seen.push(key);
    let me = crate::game::player().and_then(|p| p.entity_id()).unwrap_or(-1);
    log::line(&format!(
        "enemyfx: boss sp add via {via}: entity {entity} id {id} ret {ret} (source chr {r9:#x} entity {src}, me {me}, r8 {r8:#x}; a {a} b {b} vec {vec4:#x} f {f:.2} c {c} d {d} e {e}; host role {})",
        crate::nsession::is_host_now()
    ));
}

extern "C" fn core_detour(
    chr: usize,
    id: i32,
    r8: usize,
    r9: usize,
    a: u8,
    b: u8,
    vec4: usize,
    f: f32,
    c: u8,
    d: i32,
    e: u8,
) -> u8 {
    let t = CORE_TRAMP.load(Ordering::Acquire);
    if t == 0 {
        return 0;
    }
    let f_orig: ApplyCoreFn = unsafe { std::mem::transmute(t) };
    // v1.3.7.7: after choosing Die on the vanilla death screen the CSDeadStep is ended
    // but the dead local player keeps receiving SpEffect 8002 ("死" art) / 8007 during
    // phase B. Refuse those two on our own player while the phase B wait is live.
    if (id == crate::bossrules::SP_DEATH_ART || id == crate::bossrules::SP_NO_RESURRECT)
        && crate::bossrules::suppress_death_visuals()
        && crate::game::player().is_some_and(|p| p.0 == chr)
    {
        let n = DEATH_FX_BLOCKED.fetch_add(1, Ordering::Relaxed) + 1;
        if DEATH_FX_LOGS.fetch_add(1, Ordering::Relaxed) < 6 {
            log::line(&format!(
                "enemyfx: blocked death SpEffect {id} on the local player during phase B spectate (total {n})"
            ));
        }
        return 0;
    }
    let ret = f_orig(chr, id, r8, r9, a, b, vec4, f, c, d, e);
    let _ = std::panic::catch_unwind(|| note_effect("core", chr, id, r8, r9, a, b, vec4, f, c, d, e, ret));
    ret
}

extern "C" fn outer_detour(
    chr: usize,
    id: i32,
    source: usize,
    a: u8,
    b: u8,
    vec4: *const [f32; 4],
    f: f32,
    c: u8,
    d: i32,
    e: u8,
) -> u8 {
    let t = OUTER_TRAMP.load(Ordering::Acquire);
    if t == 0 {
        return 0;
    }
    if (id == crate::bossrules::SP_DEATH_ART || id == crate::bossrules::SP_NO_RESURRECT)
        && crate::bossrules::suppress_death_visuals()
        && crate::game::player().is_some_and(|p| p.0 == chr)
    {
        let n = DEATH_FX_BLOCKED.fetch_add(1, Ordering::Relaxed) + 1;
        if DEATH_FX_LOGS.fetch_add(1, Ordering::Relaxed) < 6 {
            log::line(&format!(
                "enemyfx: blocked death SpEffect {id} on the outer apply (0x9E9C00) during phase B spectate (total {n})"
            ));
        }
        return 0;
    }
    let f_orig: ApplyOuterFn = unsafe { std::mem::transmute(t) };
    let ret = f_orig(chr, id, source, a, b, vec4, f, c, d, e);
    let _ = std::panic::catch_unwind(|| note_effect("outer", chr, id, 0, source, a, b, vec4 as usize, f, c, d, e, ret));
    ret
}

pub fn install() {
    if let Some(page) = hook::install_detour(
        APPLY_OUTER_RVA,
        &APPLY_OUTER_PROLOGUE,
        outer_detour as usize,
        "SpEffect outer apply (0x9E9C00)",
    ) {
        OUTER_TRAMP.store(page, Ordering::Release);
    }
    if let Some(page) = hook::install_detour(
        APPLY_CORE_RVA,
        &APPLY_CORE_PROLOGUE,
        core_detour as usize,
        "SpEffect core add (0x9E9D10)",
    ) {
        CORE_TRAMP.store(page, Ordering::Release);
    }
}