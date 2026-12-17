//! Enemy SpEffect diagnostics / client->host sync groundwork (v1.3.7.4).
//!
//! Live 2026-12-17: the client's Shinobi Firecracker on Lady Butterfly (host-owned boss
//! 1000800) did nothing. The boss runs on the host; the client's local copy is a NetAI
//! mirror. TAE/prosthetic effect hits on the client call the game's SpEffect add, but the
//! game's own core add `0x9E9D10` skips effects on enemies this machine does not own
//! (SPEC-NATIVE-SESSION §5 / [VAR]), and no packet carries enemy SpEffects to the host.
//! So the stun never reaches the authoritative boss.
//!
//! This build hooks the core add `0x9E9D10` read-only and logs every distinct SpEffect a
//! boss body receives here (entity, id, source, flags, return) to identify the firecracker
//! stun row and whether the game refused it. The hook forwards all 11 arguments unchanged.

use std::sync::Mutex;
use std::sync::atomic::{AtomicUsize, Ordering};

use crate::game;
use crate::hook;
use crate::log;

/// Core SpEffect add (called by `0x9E9C00` and the damage path): bool(chr, id, r8, r9,
/// u8, u8, Vec4*, f32, u8, i32, u8). Prologue bytes from the dump at 0x9E9D10.
const APPLY_CORE_RVA: usize = 0x9E9D10;
const APPLY_CORE_PROLOGUE: [u8; 10] = [0x48, 0x89, 0x6C, 0x24, 0x10, 0x48, 0x89, 0x74, 0x24, 0x18];

static CORE_TRAMP: AtomicUsize = AtomicUsize::new(0);

type ApplyCoreFn = extern "C" fn(usize, i32, usize, usize, u8, u8, usize, f32, u8, i32, u8) -> u8;

static LOGGED: Mutex<Vec<(i32, i32)>> = Mutex::new(Vec::new());
const MAX_LOGS: usize = 64;

fn note_effect(chr: usize, id: i32, r8: usize, r9: usize, a: u8, b: u8, vec4: usize, f: f32, c: u8, d: i32, e: u8, ret: u8) {
    let Some(entity) = game::Chr(chr).entity_id() else { return };
    if !crate::livesync::is_local_boss_body(entity) {
        return;
    }
    let Ok(mut seen) = LOGGED.try_lock() else { return };
    if seen.iter().any(|&(en, sid)| en == entity && sid == id) {
        return;
    }
    if seen.len() >= MAX_LOGS {
        return;
    }
    seen.push((entity, id));
    let src = if r9 >= 0x10000 { game::Chr(r9).entity_id().unwrap_or(-1) } else { -1 };
    log::line(&format!(
        "enemyfx: boss sp add here: entity {entity} id {id} ret {ret} (source chr {r9:#x} entity {src}, r8 {r8:#x}; a {a} b {b} vec {vec4:#x} f {f:.2} c {c} d {d} e {e}; host role {})",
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
    let ret = f_orig(chr, id, r8, r9, a, b, vec4, f, c, d, e);
    let _ = std::panic::catch_unwind(|| note_effect(chr, id, r8, r9, a, b, vec4, f, c, d, e, ret));
    ret
}

pub fn install() {
    let Some(page) = hook::install_detour(
        APPLY_CORE_RVA,
        &APPLY_CORE_PROLOGUE,
        core_detour as usize,
        "SpEffect core add (0x9E9D10)",
    ) else {
        return;
    };
    CORE_TRAMP.store(page, Ordering::Release);
}