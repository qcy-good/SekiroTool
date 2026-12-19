//! Enemy SpEffect hooks: block the dead local player's death art during phase B
//! spectate (v1.3.7.7) and swap a remote firecracker's source to the host player
//! before the core SpEffect add (v1.3.7.30/32).
//!
//! v1.3.7.39 removed the v1.3.7.24–v1.3.7.38 diagnostics that lived here (Boss
//! SpEffect logging, the 0x9E9F53 hit-call observer, delayed firecracker samples
//! and the disproven SpEffect-35 perilous-warning experiment). The exact hook
//! sites are recorded in the unit handover doc §13 for easy re-adding.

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

/// v1.3.7.29: Shinobi Firecracker and its three upgrades. Logs from both ends (12/19
/// 19:06, clock offset +40 s) show the host already receives the client's apply call:
/// `entity <boss> id 104010/104011/104012/104015 ... source remote chr ... is_me 0,
/// ret 0`. The core add rejects a remote-chr source, so the stun never lands on the
/// authoritative boss. Re-run the same core add with the host player as source (the
/// call the host's own firecracker uses, ret 1).
/// v1.3.7.32: 104030 is the firecracker effect that actually lands on the boss in the
/// host's own log (`id 104030 ret 1` with source ME), while the client's remote 104030
/// arrived with the client's proxy as source and got `ret 0`. The v1.3.7.30/31 swap
/// only matched 104010/104011/104012/104015, so the stun effect itself never landed.
const FIRECRACKER_IDS: [i32; 5] = [104010, 104011, 104012, 104015, 104030];

fn is_firecracker(id: i32) -> bool {
    FIRECRACKER_IDS.contains(&id)
}

type ApplyCoreFn = extern "C" fn(usize, i32, usize, usize, u8, u8, usize, f32, u8, i32, u8) -> u8;
type ApplyOuterFn = extern "C" fn(usize, i32, usize, u8, u8, *const [f32; 4], f32, u8, i32, u8) -> u8;

static DEATH_FX_BLOCKED: AtomicU32 = AtomicU32::new(0);
static DEATH_FX_LOGS: AtomicU32 = AtomicU32::new(0);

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
    // v1.3.7.30: v1.3.7.29 retried after a ret 0 call, but the boss still did not
    // stagger. Swap the remote proxy source for the host player BEFORE the single
    // core add (same as the host's own firecracker) instead of calling twice.
    let mut src = r9;
    if is_firecracker(id) && crate::nsession::is_host_now() {
        let me = game::player().map_or(0, |p| p.0);
        let boss = game::Chr(chr).entity_id().is_some_and(crate::livesync::is_local_boss_body);
        if me != 0 && r9 != me && boss {
            src = me;
        }
    }
    f_orig(chr, id, r8, src, a, b, vec4, f, c, d, e)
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
    f_orig(chr, id, source, a, b, vec4, f, c, d, e)
}

pub fn install() {
    if let Some(page) = hook::install_detour(
        APPLY_OUTER_RVA,
        &APPLY_OUTER_PROLOGUE,
        outer_detour as *const () as usize,
        "SpEffect outer apply (0x9E9C00)",
    ) {
        OUTER_TRAMP.store(page, Ordering::Release);
    }
    if let Some(page) = hook::install_detour(
        APPLY_CORE_RVA,
        &APPLY_CORE_PROLOGUE,
        core_detour as *const () as usize,
        "SpEffect core add (0x9E9D10)",
    ) {
        CORE_TRAMP.store(page, Ordering::Release);
    }
}