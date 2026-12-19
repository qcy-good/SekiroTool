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
use std::sync::atomic::{AtomicU32, AtomicU64, AtomicUsize, Ordering};

use crate::game;
use crate::hook;
use crate::log;

/// v1.3.7.25: the v1.3.7.24 log (host + client, 12/19 16:22) saw NO player-sourced
/// SpEffect on any boss through `0x9E9C00` / `0x9E9D10`, even on the host that owns the
/// boss. So the hit path must use another apply: the call at `0x9E9F53` -> `0x9F8320`
/// (11 args; the call site Sekiro Online hooks for enemy SpEffect sync, SPEC-NATIVE-
/// SESSION stage 5). Hook that call site and dump every call that involves a boss body
/// or our own player (first 4 calls unconditionally) without touching the registers.
const HIT_CALL_RVA: usize = 0x9E9F53;
const HIT_FN_RVA: usize = 0x9F8320;
/// `E8 C8 E3 00 00` = call 0x9F8320 from 0x9E9F53 (0x9E9F58 + 0xE3C8).
const HIT_CALL_ORIG: [u8; 5] = [0xE8, 0xC8, 0xE3, 0x00, 0x00];

static HIT_OBSERVER: AtomicUsize = AtomicUsize::new(0);
static HIT_ORIG: AtomicUsize = AtomicUsize::new(0);
static HIT_CALLS: AtomicU64 = AtomicU64::new(0);
static HIT_SEEN: Mutex<Vec<[u64; 11]>> = Mutex::new(Vec::new());
/// v1.3.7.26: 256 filled in the first ~44 s with self-adds (`a0 == a2 == ME`, buffs
/// ids 220900/9281/109023...), so no fight-time call was ever recorded. Only
/// cross-entity calls (target != source) involving a boss body or our player are kept.
const MAX_HIT_LOGS: usize = 512;

/// Register/stack snapshot taken by the asm stub. Layout must match the stub offsets.
#[repr(C)]
struct HitCall {
    rcx: u64,
    rdx: u64,
    r8: u64,
    r9: u64,
    rcx_saved_rax: u64,
    r10: u64,
    r11: u64,
    stack_args: *const u64,
    xmm: [u64; 8],
}

std::arch::global_asm!(
    r#"
.globl coop_sp_hit_stub
coop_sp_hit_stub:
    sub rsp, 0x158
    mov [rsp+0x00], rcx
    mov [rsp+0x08], rdx
    mov [rsp+0x10], r8
    mov [rsp+0x18], r9
    mov [rsp+0x20], rax
    mov [rsp+0x28], r10
    mov [rsp+0x30], r11
    movdqu [rsp+0x40], xmm0
    movdqu [rsp+0x50], xmm1
    movdqu [rsp+0x60], xmm2
    movdqu [rsp+0x70], xmm3
    lea rax, [rsp+0x180]
    mov [rsp+0x38], rax
    mov rcx, rsp
    mov rax, qword ptr [rip + {obs}]
    sub rsp, 0x20
    call rax
    add rsp, 0x20
    movdqu xmm3, [rsp+0x70]
    movdqu xmm2, [rsp+0x60]
    movdqu xmm1, [rsp+0x50]
    movdqu xmm0, [rsp+0x40]
    mov r11, [rsp+0x30]
    mov r10, [rsp+0x28]
    mov rax, [rsp+0x20]
    mov r9, [rsp+0x18]
    mov r8, [rsp+0x10]
    mov rdx, [rsp+0x08]
    mov rcx, [rsp+0x00]
    add rsp, 0x158
    mov rax, qword ptr [rip + {orig}]
    jmp rax
"#,
    obs = sym HIT_OBSERVER,
    orig = sym HIT_ORIG,
);

unsafe extern "C" {
    fn coop_sp_hit_stub();
}

fn hit_arg_tag(v: u64, me: u64) -> Option<String> {
    if v == 0 {
        return None;
    }
    if me != 0 && v == me {
        return Some("ME".into());
    }
    if v < 0x100_0000 {
        return Some(format!("{v}"));
    }
    let p = v as usize;
    if let Some(ent) = game::Chr(p).entity_id() {
        if crate::livesync::is_local_boss_body(ent) {
            return Some(format!("boss({ent})"));
        }
        if game::read::<usize>(p + 0x1FF8).is_some() {
            return Some(format!("chr({ent})"));
        }
    }
    None
}

fn is_boss_ptr(v: u64) -> bool {
    v >= 0x10000 && game::Chr(v as usize).entity_id().is_some_and(crate::livesync::is_local_boss_body)
}

fn hit_cross_interesting(a: &[u64; 11], me: u64) -> bool {
    if a[0] == a[2] {
        return false;
    }
    let involves = |v: u64| is_boss_ptr(v) || (me != 0 && v == me);
    involves(a[0]) || involves(a[2])
}

extern "C" fn observe_sp_hit(p: *const HitCall) {
    let _ = std::panic::catch_unwind(|| unsafe {
        let c = &*p;
        let mut a = [0u64; 11];
        a[0] = c.rcx;
        a[1] = c.rdx;
        a[2] = c.r8;
        a[3] = c.r9;
        let st = c.stack_args as usize;
        for i in 0..7 {
            a[4 + i] = game::read::<u64>(st + i * 8).unwrap_or(0);
        }
        let me = game::player().map(|pl| pl.0 as u64).unwrap_or(0);
        let boss = hit_cross_interesting(&a, me);
        let n = HIT_CALLS.fetch_add(1, Ordering::Relaxed) + 1;
        if !boss {
            return;
        }
        let Ok(mut seen) = HIT_SEEN.try_lock() else { return };
        if seen.len() >= MAX_HIT_LOGS || seen.iter().any(|&k| k == a) {
            return;
        }
        seen.push(a);
        let tags: Vec<String> = a
            .iter()
            .enumerate()
            .filter_map(|(i, &v)| hit_arg_tag(v, me).map(|t| format!("a{i}={t}")))
            .collect();
        log::line(&format!(
            "enemyfx: hit sp call 9E9F53 #{n} cross={boss}: {} | raw {a:016x?} | xmm {:016x?} | host role {}",
            tags.join(" "),
            c.xmm,
            crate::nsession::is_host_now()
        ));
    });
}

fn install_hit_call_hook() {
    let base = game::module_base();
    let site = base + HIT_CALL_RVA;
    let Some(found) = game::read::<[u8; 5]>(site) else { return };
    if found != HIT_CALL_ORIG {
        log::line(&format!("enemyfx: hit call site bytes {found:02x?} unexpected, not hooking"));
        return;
    }
    let Some(page) = hook::alloc_near_pub(site) else {
        log::line("enemyfx: no near page for the hit call hook");
        return;
    };
    let mut tr = [0u8; 12];
    tr[0] = 0x48;
    tr[1] = 0xB8; // mov rax, imm64
    tr[2..10].copy_from_slice(&(coop_sp_hit_stub as *const () as usize as u64).to_le_bytes());
    tr[10] = 0xFF; // jmp rax
    tr[11] = 0xE0;
    unsafe { std::ptr::copy_nonoverlapping(tr.as_ptr(), page as *mut u8, 12) };
    let rel = (page as i64 - (site as i64 + 5)) as i32;
    let mut new = found;
    new[1..5].copy_from_slice(&rel.to_le_bytes());
    HIT_ORIG.store(base + HIT_FN_RVA, Ordering::Release);
    HIT_OBSERVER.store(observe_sp_hit as *const () as usize, Ordering::Release);
    if hook::patch_code(HIT_CALL_RVA, &found, &new, "SpEffect hit call (0x9E9F53)") {
        log::line("enemyfx: 9E9F53 call hook live (calls 0x9F8320 through coop_sp_hit_stub)");
    }
}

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
const FIRECRACKER_IDS: [i32; 4] = [104010, 104011, 104012, 104015];
static FIRECRACKER_RETRIES: AtomicU32 = AtomicU32::new(0);

fn is_firecracker(id: i32) -> bool {
    FIRECRACKER_IDS.contains(&id)
}

type ApplyCoreFn = extern "C" fn(usize, i32, usize, usize, u8, u8, usize, f32, u8, i32, u8) -> u8;
type ApplyOuterFn = extern "C" fn(usize, i32, usize, u8, u8, *const [f32; 4], f32, u8, i32, u8) -> u8;

static LOGGED: Mutex<Vec<(u8, i32, i32, i32, u8)>> = Mutex::new(Vec::new());
/// v1.3.7.24: 64 filled up in the first minute with the bosses' own scripted buffs
/// (220900, 2002xx, ...), so anything later (a player's firecracker) was dropped.
/// 512 leaves room for the fight; the log line now names the entry (`outer` / `core`)
/// and our own player entity to tell a client's own attempt from the host's.
const MAX_LOGS: usize = 1024;
static DEATH_FX_BLOCKED: AtomicU32 = AtomicU32::new(0);
static DEATH_FX_LOGS: AtomicU32 = AtomicU32::new(0);

fn note_effect(via: &str, chr: usize, id: i32, r8: usize, r9: usize, a: u8, b: u8, vec4: usize, f: f32, c: u8, d: i32, e: u8, ret: u8) {
    let Some(entity) = game::Chr(chr).entity_id() else { return };
    if !crate::livesync::is_local_boss_body(entity) {
        return;
    }
    let src = if r9 >= 0x10000 { game::Chr(r9).entity_id().unwrap_or(-1) } else { -1 };
    // v1.3.7.26: a boss adding an effect to itself (the startup buffs 220900 / 2002xx /
    // 3710xxx and every phase change) is noise; keep only another chr/our player as source.
    if r9 == chr || (src >= 0 && src == entity) {
        return;
    }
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
    let me = crate::game::player().map_or(0, |p| p.0);
    let is_me = if r9 == me && me != 0 { 1 } else { 0 };
    log::line(&format!(
        "enemyfx: boss sp add via {via}: entity {entity} id {id} ret {ret} (source chr {r9:#x} entity {src}, is_me {is_me}, r8 {r8:#x}; a {a} b {b} vec {vec4:#x} f {f:.2} c {c} d {d} e {e}; host role {})",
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
    let mut ret = f_orig(chr, id, r8, r9, a, b, vec4, f, c, d, e);
    // v1.3.7.29: a client's firecracker reaches the host as a core-add from the remote
    // proxy chr; the game returns 0 for that source. Re-apply the exact same effect on
    // the host-owned boss with our own player as source so the stun is authoritative.
    if ret == 0 && is_firecracker(id) && crate::nsession::is_host_now() {
        let me = game::player().map_or(0, |p| p.0);
        let boss = game::Chr(chr).entity_id().is_some_and(crate::livesync::is_local_boss_body);
        if me != 0 && r9 != me && boss {
            let retry = f_orig(chr, id, r8, me, a, b, vec4, f, c, d, e);
            let n = FIRECRACKER_RETRIES.fetch_add(1, Ordering::Relaxed) + 1;
            if n <= 16 {
                let entity = game::Chr(chr).entity_id().unwrap_or(-1);
                log::line(&format!(
                    "enemyfx: remote firecracker id {id} on boss {entity} ret 0 with remote source; retried with ME -> ret {retry} (#{n})"
                ));
            }
            ret = retry;
        }
    }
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
    install_hit_call_hook();
}