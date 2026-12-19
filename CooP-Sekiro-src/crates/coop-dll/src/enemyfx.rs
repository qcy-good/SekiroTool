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

use std::collections::VecDeque;
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, AtomicUsize, Ordering};
use std::time::Instant;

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
/// v1.3.7.32: 104030 is the firecracker effect that actually lands on the boss in the
/// host's own log (`id 104030 ret 1` with source ME), while the client's remote 104030
/// arrived with the client's proxy as source and got `ret 0` (host log 20:34: 1797683722
/// entity 1400473 / 1110800 `id 104030 ret 0 (source ... is_me 0)`). The v1.3.7.30/31
/// swap only matched 104010/104011/104012/104015, so the stun effect itself never landed.
const FIRECRACKER_IDS: [i32; 5] = [104010, 104011, 104012, 104015, 104030];
static FIRECRACKER_RETRIES: AtomicU32 = AtomicU32::new(0);

fn is_firecracker(id: i32) -> bool {
    FIRECRACKER_IDS.contains(&id)
}

/// v1.3.7.30: MENU_PARAM_ST.player_danger_sp (row 0 = 35): the SpEffect the game
/// puts on the player who is being warned about a perilous attack. The host sees the
/// warning for its own player; a warning meant for a client lands on that client's
/// proxy chr on the host (or on the wrong local player), so relay it to the owner.
pub const PTYPE_DANGER: u32 = 0xAF64;
const DANGER_SP: i32 = 35;
static DANGER_OUTBOX: Mutex<VecDeque<u8>> = Mutex::new(VecDeque::new());
static DANGER_LOGS: AtomicU32 = AtomicU32::new(0);
/// v1.3.7.31: direct watch of the local player's SpEffect list for id 35 (any apply
/// path, not only the two hooked functions). Logged on every present/absent flip.
static SP35_LAST: AtomicBool = AtomicBool::new(false);
static SP35_AT: AtomicU64 = AtomicU64::new(0);
/// v1.3.7.32: SpEffect 35 is not necessarily applied to our own player through the two
/// hooked functions (the v1.3.7.31 log had zero hits and zero list entries on both
/// machines). Poll every player proxy and every local boss body as well, and relay a
/// proxy's 35 to its owner so the client can see whether applying 35 shows the 危 icon.
static SP35_PROXY: Mutex<Vec<(u8, bool)>> = Mutex::new(Vec::new());
static SP35_OTHER: Mutex<Vec<(String, bool)>> = Mutex::new(Vec::new());
static SP35_OTHER_LOGS: AtomicU32 = AtomicU32::new(0);
/// v1.3.7.31: firecracker checks after the core add: does the SpEffect actually stay
/// in the boss's list (immediate, +200 ms, +700 ms)?
struct FcCheck {
    at: Instant,
    chr: usize,
    entity: i32,
    id: i32,
    delay_ms: u64,
    swapped: bool,
}
static FC_CHECKS: Mutex<Vec<FcCheck>> = Mutex::new(Vec::new());
static FC_CHECK_LOGS: AtomicU32 = AtomicU32::new(0);
static FC_ANIM_PLAYS: AtomicU32 = AtomicU32::new(0);

/// Frame task: direct SpEffect-35 watch on our own player plus the delayed firecracker
/// list checks queued by `core_detour`.
pub fn tick() {
    let now_ms = game::now_ms();
    let at = SP35_AT.load(Ordering::Relaxed);
    if now_ms.saturating_sub(at) >= 100 {
        SP35_AT.store(now_ms, Ordering::Relaxed);
        let has = game::player().is_some_and(|p| crate::statelog::sp_ids(p.0).contains(&DANGER_SP));
        let prev = SP35_LAST.swap(has, Ordering::Relaxed);
        if has != prev && DANGER_LOGS.fetch_add(1, Ordering::Relaxed) < 96 {
            log::line(&format!(
                "enemyfx: local player SpEffect 35 {} in list (role {})",
                if has { "present" } else { "gone" },
                if crate::nsession::is_host_now() { "host" } else { "client" }
            ));
        }
        let role = if crate::nsession::is_host_now() { "host" } else { "client" };
        if let Ok(mut seen) = SP35_PROXY.try_lock() {
            for (slot, chr) in crate::native::remote_chrs() {
                let has = crate::statelog::sp_ids(chr).contains(&DANGER_SP);
                let old = seen.iter().find(|&&(s, _)| s == slot).map(|&(_, h)| h).unwrap_or(false);
                if has == old {
                    continue;
                }
                if let Some(e) = seen.iter_mut().find(|e| e.0 == slot) {
                    e.1 = has;
                } else {
                    seen.push((slot, has));
                }
                let queued = has && crate::nsession::is_host_now();
                if queued {
                    queue_danger(slot);
                }
                if SP35_OTHER_LOGS.fetch_add(1, Ordering::Relaxed) < 96 {
                    log::line(&format!(
                        "enemyfx: SpEffect 35 {} on proxy(peer {slot}) chr {chr:#x} (role {role}{})",
                        if has { "present" } else { "gone" },
                        if queued { ", relayed to its owner" } else { "" }
                    ));
                }
            }
        }
        if let Ok(mut seen) = SP35_OTHER.try_lock() {
            for chr in crate::nsession::enemy_chrs() {
                let Some(ent) = chr.entity_id() else { continue };
                if !crate::livesync::is_local_boss_body(ent) {
                    continue;
                }
                let has = crate::statelog::sp_ids(chr.0).contains(&DANGER_SP);
                let key = format!("boss({ent})");
                let old = seen.iter().find(|(k, _)| *k == key).map(|(_, h)| *h).unwrap_or(false);
                if has == old {
                    continue;
                }
                if let Some(e) = seen.iter_mut().find(|(k, _)| *k == key) {
                    e.1 = has;
                } else {
                    seen.push((key.clone(), has));
                }
                if SP35_OTHER_LOGS.fetch_add(1, Ordering::Relaxed) < 96 {
                    log::line(&format!(
                        "enemyfx: SpEffect 35 {} on {key} chr {:#x} (role {role})",
                        if has { "present" } else { "gone" },
                        chr.0
                    ));
                }
            }
        }
    }
    let now = Instant::now();
    let mut due = Vec::new();
    if let Ok(mut q) = FC_CHECKS.try_lock() {
        let (keep, fire): (Vec<_>, Vec<_>) = q.drain(..).partition(|c| c.at > now);
        *q = keep;
        due = fire;
    }
    for c in due {
        let sp = crate::statelog::sp_ids(c.chr);
        let has = sp.contains(&c.id);
        let fc: Vec<i32> = sp.iter().copied().filter(|x| (104000..=104999).contains(x)).collect();
        let anim = crate::anim::Probe::default().current(game::Chr(c.chr));
        if FC_CHECK_LOGS.fetch_add(1, Ordering::Relaxed) < 160 {
            log::line(&format!(
                "enemyfx: firecracker check +{}ms: entity {} id {} chr {:#x} sp_has {} fc_sp {:?} anim {:?} (swapped {})",
                c.delay_ms, c.entity, c.id, c.chr, has, fc, anim, c.swapped
            ));
        }
    }
}

fn note_danger(chr: usize, source: usize, action: &str, extra: &str) {
    let n = DANGER_LOGS.fetch_add(1, Ordering::Relaxed) + 1;
    if n > 96 {
        return;
    }
    let me = game::player().map_or(0, |p| p.0);
    let target = if me != 0 && chr == me {
        "ME".to_string()
    } else if let Some(peer) = crate::native::peer_of_chr(chr) {
        format!("proxy(peer {})", peer.slot())
    } else if let Some(ent) = game::Chr(chr).entity_id() {
        format!("chr({ent})")
    } else {
        format!("ptr({chr:#x})")
    };
    let src = game::Chr(source).entity_id().map_or("ptr".to_string(), |e| format!("chr({e})"));
    log::line(&format!(
        "enemyfx: danger sp 35 {action}: target {target} src {src} {extra} host role {} (#{n})",
        crate::nsession::is_host_now()
    ));
}

/// Which player a host-owned boss is currently locked onto: Some(0) = host player,
/// Some(slot) = a client slot, None = not a boss / no chr target.
fn boss_target_slot(source: usize, me: usize) -> Option<u8> {
    if source < 0x10000 || me == 0 {
        return None;
    }
    let ent = game::Chr(source).entity_id()?;
    if !crate::livesync::is_local_boss_body(ent) {
        return None;
    }
    let nid = crate::netai::net_id(game::Chr(source))?;
    let e = crate::netai::entry(nid)?;
    let mode = game::read::<i32>(e.behavior + crate::netai::BEH_TARGET_MODE)?;
    if mode != crate::netai::TARGET_CHR {
        return None;
    }
    let target_nid = game::read::<i32>(e.behavior + crate::netai::BEH_TARGET)? as u32 & 0xFFFF;
    let my_nid = crate::netai::net_id_of(game::Chr(me)).unwrap_or(0) as u32;
    if target_nid == my_nid {
        return Some(0);
    }
    if (0xA001..=0xA005).contains(&target_nid) {
        return Some((target_nid - 0xA000) as u8);
    }
    None
}

fn queue_danger(slot: u8) {
    if slot == 0 || slot >= crate::peers::MAX_PLAYERS as u8 {
        return;
    }
    if let Ok(mut q) = DANGER_OUTBOX.lock() {
        if q.len() >= 16 {
            q.pop_front();
        }
        q.push_back(slot);
    }
}

/// net.rs: targeted DANGER packets for peers that currently want raw packets.
pub fn take_outbound(forward: bool) -> Vec<(u8, Vec<u8>)> {
    if !forward {
        return Vec::new();
    }
    let Ok(mut q) = DANGER_OUTBOX.lock() else { return Vec::new() };
    q.drain(..).map(|slot| (slot, vec![b'D'])).collect()
}

/// net.rs: a peer's raw DANGER notification. Only the host sends it, only to the
/// client whose player the boss is locked on.
pub fn on_raw(from: crate::peers::PeerId, ptype: u32, data: &[u8]) -> bool {
    if ptype != PTYPE_DANGER {
        return false;
    }
    let _ = std::panic::catch_unwind(|| {
        if data.first() != Some(&b'D') || crate::nsession::is_host_now() {
            return;
        }
        let me = game::player().map_or(0, |p| p.0);
        let ret = apply_danger_local();
        note_danger(me, 0, &format!("relayed from peer {} -> apply", from.slot()), &format!("ret {ret}"));
    });
    true
}

fn apply_danger_local() -> u8 {
    let me = game::player().map_or(0, |p| p.0);
    let t = CORE_TRAMP.load(Ordering::Acquire);
    if me == 0 || t == 0 {
        return 0;
    }
    let f: ApplyCoreFn = unsafe { std::mem::transmute(t) };
    f(me, DANGER_SP, 0, me, 0, 0, 0, 1.0, 0, 0, 0)
}

/// true = do not run the original apply for this call (host warning meant for a
/// client, or a client's local boss mirror warning; the host sends the one that counts).
/// `via` = which hooked entry saw it (outer 0x9E9C00 / core 0x9E9D10).
fn route_danger(chr: usize, source: usize, via: &str) -> bool {
    if source == 0 {
        return false;
    }
    let me = game::player().map_or(0, |p| p.0);
    if me == 0 {
        return false;
    }
    if crate::nsession::is_host_now() {
        let src_boss = game::Chr(source).entity_id().is_some_and(crate::livesync::is_local_boss_body);
        let target_slot = if src_boss { boss_target_slot(source, me) } else { None };
        if chr == me {
            if let Some(slot) = target_slot.filter(|&s| s != 0) {
                queue_danger(slot);
                note_danger(chr, source, &format!("{via}: host blocked local 35 + queued peer"), &format!("boss slot {slot}"));
                return true;
            }
            note_danger(chr, source, &format!("{via}: host allowed local 35"), &format!("boss slot {target_slot:?}"));
            return false;
        }
        if let Some(peer) = crate::native::peer_of_chr(chr) {
            let slot = peer.slot();
            let same = target_slot == Some(slot);
            if same || target_slot.is_none() {
                queue_danger(slot);
            }
            note_danger(chr, source, &format!("{via}: host saw proxy 35 + queued owner"), &format!("peer slot {slot}, boss slot {target_slot:?}"));
            return true;
        }
        note_danger(chr, source, &format!("{via}: host saw other target 35"), &format!("boss slot {target_slot:?}"));
        return false;
    }
    // Client: the local boss mirror's attack timeline can raise 35 on our player even
    // when the authoritative host boss is locked on the host. The host sends the real one.
    if chr == me {
        let src_boss = game::Chr(source).entity_id().is_some_and(crate::livesync::is_local_boss_body);
        if src_boss {
            note_danger(chr, source, &format!("{via}: client suppressed local boss 35 (host decides)"), "");
            return true;
        }
    }
    note_danger(chr, source, &format!("{via}: client saw 35 (not suppressed)"), "");
    false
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
    if id == DANGER_SP && route_danger(chr, r9, "core") {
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
            let n = FIRECRACKER_RETRIES.fetch_add(1, Ordering::Relaxed) + 1;
            if n <= 16 {
                let entity = game::Chr(chr).entity_id().unwrap_or(-1);
                log::line(&format!(
                    "enemyfx: remote firecracker id {id} on boss {entity}: source swapped remote -> ME before core add (#{n})"
                ));
            }
        }
    }
    let ret = f_orig(chr, id, r8, src, a, b, vec4, f, c, d, e);
    if is_firecracker(id) {
        let entity = game::Chr(chr).entity_id().unwrap_or(-1);
        let swapped = src != r9;
        // v1.3.7.36: host's own 104030 firecracker makes the boss play the native
        // hit-reaction animation (anim 20110 on both 1110800 and 1400473 in the
        // 22:36/21:58 logs). The remote 104030 lands (SpEffect ret 1) but never
        // starts that behavior, so the boss keeps its attack animation. Try raising
        // the same animation event directly on the authoritative body.
        if swapped && ret != 0 && id == 104030 && entity > 0
            && crate::livesync::is_local_boss_body(entity)
        {
            let body = game::Chr(chr);
            let we = crate::anim::play_wevent(body, 20110);
            let pl = crate::anim::play(body, 20110);
            let n = FC_ANIM_PLAYS.fetch_add(1, Ordering::Relaxed) + 1;
            if n <= 32 {
                log::line(&format!(
                    "enemyfx: remote firecracker trying native anim 20110 on boss {entity}: play_wevent {we:?} play {pl:?} (#{n})"
                ));
            }
        }
        let sp_now = crate::statelog::sp_ids(chr);
        let has = sp_now.contains(&id);
        let fc: Vec<i32> = sp_now.iter().copied().filter(|x| (104000..=104999).contains(x)).collect();
        if FC_CHECK_LOGS.fetch_add(1, Ordering::Relaxed) < 48 {
            log::line(&format!(
                "enemyfx: firecracker after core: entity {entity} id {id} ret {ret} swapped {swapped} sp_has {has} fc_sp {fc:?} role {}",
                if crate::nsession::is_host_now() { "host" } else { "client" }
            ));
        }
        if entity > 0 && let Ok(mut q) = FC_CHECKS.try_lock() {
            q.push(FcCheck { at: Instant::now() + std::time::Duration::from_millis(200), chr, entity, id, delay_ms: 200, swapped });
            q.push(FcCheck { at: Instant::now() + std::time::Duration::from_millis(700), chr, entity, id, delay_ms: 700, swapped });
            q.push(FcCheck { at: Instant::now() + std::time::Duration::from_millis(1200), chr, entity, id, delay_ms: 1200, swapped });
            q.push(FcCheck { at: Instant::now() + std::time::Duration::from_millis(1800), chr, entity, id, delay_ms: 1800, swapped });
            q.push(FcCheck { at: Instant::now() + std::time::Duration::from_millis(2600), chr, entity, id, delay_ms: 2600, swapped });
            q.push(FcCheck { at: Instant::now() + std::time::Duration::from_millis(3500), chr, entity, id, delay_ms: 3500, swapped });
        }
    }
    if is_firecracker(id) && crate::nsession::is_host_now() && src != r9 {
        let n = FIRECRACKER_RETRIES.load(Ordering::Relaxed);
        if n <= 16 {
            let entity = game::Chr(chr).entity_id().unwrap_or(-1);
            log::line(&format!(
                "enemyfx: remote firecracker id {id} on boss {entity} core add with ME source -> ret {ret} (#{n})"
            ));
        }
        // v1.3.7.35: drop the FreezeAi substitute for 104030. The user wants the
        // same native firecracker hit effect/animation as the host's own cast;
        // the source swap above already made the native hit call accept 104030
        // (ret 1, anim 41500 in the 22:05 log). The longer check timeline below
        // will tell us whether the native stagger animation runs its full
        // course without any FreezeAi help.
    }
    let _ = std::panic::catch_unwind(|| note_effect("core", chr, id, r8, src, a, b, vec4, f, c, d, e, ret));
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
    if id == DANGER_SP && route_danger(chr, source, "outer") {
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