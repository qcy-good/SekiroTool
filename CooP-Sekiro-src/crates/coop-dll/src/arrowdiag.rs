//! v1.3.7.26 diagnostic: Genichiro's air rapid-fire arrows hitting the wrong player.
//!
//! Enemy bullets are not in the player bullet sync (`artfx` sees no foreign records:
//! `other owners skipped 0`), so each machine's boss copy spawns its own arrow
//! entities locally from its TAE/NetAI playback. To see which copy creates what and
//! with which owner/target, patch every call site of `0xB1A960` (the bullet manager's
//! create-from-param routine the type-63 receive loop also calls) to a near stub that
//! passes the call-site RVA in r9 and jumps to `spy_create`. `spy_create` logs the
//! param and scans the whole 0xE0-byte record for readable pointers, labelling local
//! player / boss / player-netId entries without calling game code on random words.
//! `spy_create` logs the bullet id, handle, raw bytes and the matched pointers, then
//! tail-calls the original function. Purely observational; no registers or return
//! values are changed (r9 is volatile in the Win64 ABI; the routine takes 3 args).

use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};

use crate::game;
use crate::hook;
use crate::log;

const FN_CREATE_RVA: usize = 0xB1A960;
const MAX_SITES: usize = 96;
const MAX_LOGS: u32 = 512;

type CreateFn = extern "C" fn(usize, *mut i32, usize) -> *mut i32;

static TRIED: AtomicBool = AtomicBool::new(false);
static LOGS: AtomicU32 = AtomicU32::new(0);

/// Called once per frame from `artfx::tick` after artfx's own install attempt, so
/// artfx's patched call site (`0xB1D7FB`, already `E9`) is never touched.
pub fn ensure_installed() {
    if TRIED.swap(true, Ordering::AcqRel) {
        return;
    }
    if let Err(e) = std::panic::catch_unwind(install) {
        log::line(&format!("arrowdiag: install panicked: {e:?}"));
    }
}

/// Virtual address and size of the module's `.text` section.
fn text_range() -> Option<(usize, usize)> {
    let base = game::module_base();
    if base == 0 || game::read::<u16>(base)? != 0x5A4D {
        return None;
    }
    let lfanew = game::read::<i32>(base + 0x3C)? as usize;
    let nsec = game::read::<u16>(base + lfanew + 6)? as usize;
    let optsz = game::read::<u16>(base + lfanew + 20)? as usize;
    let sec = base + lfanew + 24 + optsz;
    for i in 0..nsec {
        let o = sec + i * 40;
        let mut name = [0u8; 8];
        if !game::read_bytes(o, &mut name) {
            return None;
        }
        if &name[..5] == b".text" {
            let vsz = game::read::<u32>(o + 8)? as usize;
            let va = game::read::<u32>(o + 12)? as usize;
            return Some((base + va, vsz));
        }
    }
    None
}

fn install() {
    let base = game::module_base();
    let fn_addr = base + FN_CREATE_RVA;
    let Some((text, size)) = text_range() else {
        log::line("arrowdiag: .text section not found, bullet-create spy NOT installed");
        return;
    };
    let mut sites: Vec<usize> = Vec::new();
    unsafe {
        let bytes = std::slice::from_raw_parts(text as *const u8, size);
        let mut i = 0;
        while i + 5 <= size {
            if bytes[i] == 0xE8 {
                let rel = i32::from_le_bytes([bytes[i + 1], bytes[i + 2], bytes[i + 3], bytes[i + 4]]);
                let target = (text + i + 5) as i64 + rel as i64;
                if target == fn_addr as i64 {
                    sites.push(text + i);
                    if sites.len() >= MAX_SITES {
                        break;
                    }
                }
            }
            i += 1;
        }
    }
    if sites.is_empty() {
        log::line("arrowdiag: no call sites of 0xB1A960 found (enemy arrows are created elsewhere)");
        return;
    }
    let Some(page) = hook::alloc_near_pub(text) else {
        log::line("arrowdiag: no near page for the bullet-create spy");
        return;
    };
    let mut edits: Vec<(usize, [u8; 4], [u8; 4])> = Vec::new();
    let mut rvas: Vec<String> = Vec::new();
    for (idx, &site) in sites.iter().enumerate() {
        let stub = page + idx * 32;
        let mut code = [0u8; 22];
        code[0] = 0x49;
        code[1] = 0xB9; // mov r9, site RVA (volatile; the routine takes 3 args)
        code[2..10].copy_from_slice(&((site - base) as u64).to_le_bytes());
        code[10] = 0x48;
        code[11] = 0xB8; // mov rax, spy_create
        code[12..20].copy_from_slice(&(spy_create as *const () as usize as u64).to_le_bytes());
        code[20] = 0xFF;
        code[21] = 0xE0; // jmp rax
        unsafe { std::ptr::copy_nonoverlapping(code.as_ptr(), stub as *mut u8, code.len()) };
        // Keep the original E8 `call` opcode and only retarget its rel32 to the
        // stub: the call's pushed return address keeps RSP 16-byte aligned (the
        // compiler's movaps on the stack frame faults otherwise) and lets
        // spy_create's ret return to the instruction after the call.
        let old_rel = ((fn_addr as i64) - (site as i64 + 5)) as i32;
        let new_rel = (stub as i64 - (site as i64 + 5)) as i32;
        edits.push((site + 1, old_rel.to_le_bytes(), new_rel.to_le_bytes()));
        rvas.push(format!("+{:#x}", site - base));
    }
    let items: Vec<(usize, &[u8], &[u8])> = edits.iter().map(|(a, o, n)| (*a, &o[..], &n[..])).collect();
    match hook::write_frozen(&items) {
        Ok(()) => log::line(&format!(
            "arrowdiag: bullet-create spy patched {} call sites of 0xB1A960 (r9 = site RVA, logs up to {MAX_LOGS}): {}",
            sites.len(),
            rvas.join(" ")
        )),
        Err(e) => log::line(&format!(
            "arrowdiag: bullet-create spy patch failed ({e:?}), {} sites untouched",
            sites.len()
        )),
    }
}

extern "C" fn spy_create(bm: usize, out: *mut i32, param: usize, site_rva: usize) -> *mut i32 {
    let f: CreateFn = unsafe { std::mem::transmute(game::module_base() + FN_CREATE_RVA) };
    let ret = f(bm, out, param);
    let _ = std::panic::catch_unwind(|| {
        let n = LOGS.fetch_add(1, Ordering::Relaxed) + 1;
        if n == MAX_LOGS + 1 {
            log::line(&format!("arrowdiag: bullet-create log cap {MAX_LOGS} reached, later bullets not logged"));
            return;
        }
        if n > MAX_LOGS {
            return;
        }
        let handle = if ret.is_null() { -1 } else { unsafe { ret.read() } };
        let out_addr = out as usize;
        let id = game::read::<i32>(param + 4).unwrap_or(-1);
        let mut buf = [0u8; 0xE0];
        let got = game::read_bytes(param, &mut buf);
        let mut tags: Vec<String> = Vec::new();
        if got {
            let me = game::player().map(|p| p.0 as u64).unwrap_or(0);
            for off in (0..buf.len() - 7).step_by(8) {
                let v = u64::from_le_bytes(buf[off..off + 8].try_into().unwrap_or([0; 8]));
                if me != 0 && v == me {
                    tags.push(format!("me@+{off:#x}"));
                    continue;
                }
                if v < 0x10000 {
                    continue;
                }
                let p = v as usize;
                // Safe reads only: a random data word must not be fed to game code.
                if let Some(n) = game::read::<u16>(p + 0x78)
                    && (0xa000..=0xa00f).contains(&n)
                {
                    tags.push(format!("player(0x{n:04x})@+{off:#x}"));
                    continue;
                }
                let Some(e) = game::Chr(p).entity_id() else { continue };
                if crate::livesync::is_local_boss_body(e) {
                    tags.push(format!("boss({e})@+{off:#x}"));
                } else if (1..=50_000_000).contains(&e) && game::Chr(p).hp().is_some() {
                    tags.push(format!("chr({e})@+{off:#x}"));
                }
            }
        }
        let hex: Vec<String> = buf.iter().map(|b| format!("{b:02x}")).collect();
        log::line(&format!(
            "arrowdiag: bullet create site +{site_rva:#x} id {id} handle {handle:#x} bm {bm:#x} out {out_addr:#x} param {param:#x} ptrs [{}] host {} raw {}",
            tags.join(" "),
            crate::nsession::is_host_now(),
            hex.join(" ")
        ));
    });
    ret
}