//! `dup_probe` (v8.65, 2026-12-10): can a second enemy be made *in code* instead
//! of by the `双倍敌人` package's MSB placement + EMEVD driving? This answers the
//! part that decides it: whether the game's own debug character creator
//! (`WorldChrMan + 0x3148`, rtti.rs) still turns a chr id into a character that
//! **acts on its own** in a release build.
//!
//! Not to be confused with `anim::play_wevent` (0xFF1CD0): that raises a
//! behaviour-graph event (`W_EventNNNN`) on an existing character, it never
//! creates one.
//!
//! `dup_probe = 1`: two seconds after a boss gauge is up, ask the creator for one
//!   more character with that boss's own chr id, 3 m to its side, and then leave
//!   it alone — no `make_puppet`, no AI freeze, no HP write. Every second: how far
//!   it went from the spawn point, whether it threw, its HP, its entity id and
//!   which entity the gauge shows now.
//! `dup_probe = 2`: the control — an Ashina soldier (c1010) 3 m from the player,
//!   anywhere in the world, which separates "the creator is broken" from "only
//!   bosses are broken".
//!
//! One spawn per run. Nothing else in the mod changes state, so the answer is the
//! copy's own behaviour.

use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::Mutex;
use std::time::{Duration, Instant};

use crate::game::{self, Chr};
use crate::{crash, enemies, log, rtti};

/// 0 = off, 1 = copy the boss on the gauge, 2 = the c1010 control.
pub static MODE: AtomicU32 = AtomicU32::new(0);

/// A gauge (or a player) must be there this long before a character is asked for:
/// a cutscene frame or a gauge that flickers is no place to create one.
const ARM_AFTER: Duration = Duration::from_secs(2);
/// After a failed request, wait this long before asking again ("creator busy" is
/// normal for a few seconds after a load).
const RETRY_AFTER: Duration = Duration::from_secs(2);
/// The copy goes this far along +X of its source.
const OFFSET_X: f32 = 3.0;
/// Frames the creator gets to produce the character.
const CREATE_FRAMES: u32 = 180;
/// ~15 s at 60 fps, then the summary.
const WATCH_FRAMES: u32 = 900;
/// One state line per second.
const LOG_EVERY: u32 = 60;
/// Below this it never moved: nothing is driving it.
const MOVED_MIN: f32 = 0.3;
/// The creator is polled on these frames only (its state machine needs no more).
const ASK_AT: [u32; 10] = [1, 2, 3, 5, 10, 20, 30, 60, 120, 180];

static STATE: Mutex<Option<State>> = Mutex::new(None);

#[derive(Default)]
struct State {
    /// The mode this state belongs to; a different one in the file starts over.
    mode: u32,
    /// When the spawn target was first seen, for `ARM_AFTER`.
    seen_at: Option<Instant>,
    /// Throttle for a failed request.
    tried_at: Option<Instant>,
    watch: Option<Watch>,
    done: bool,
}

struct Watch {
    req: rtti::SpawnRequest,
    frame: u32,
    /// Where the character was asked to appear; distances are measured from here.
    from: [f32; 3],
    chr: Option<Chr>,
    hp0: Option<i32>,
    /// Furthest it ever got from `from`.
    far: f32,
    /// Times a throw started (rising edges, not frames).
    throws: u32,
    throwing: bool,
}

pub fn on_frame() {
    let mode = MODE.load(Ordering::Relaxed);
    if mode == 0 {
        return;
    }
    let Ok(mut guard) = STATE.lock() else { return };
    let st = guard.get_or_insert_with(State::default);
    // The file is re-read every 2 s: flipping 2 -> 1 starts the next experiment
    // in the same run, no restart.
    if st.mode != mode {
        log::line(&format!("dup: probe mode {mode}"));
        *st = State::default();
        st.mode = mode;
    }
    if st.done {
        return;
    }
    match st.watch.take() {
        Some(mut w) => {
            crash::breadcrumb("dup probe watch");
            if drive(&mut w) {
                st.done = true;
            } else {
                st.watch = Some(w);
            }
        }
        None => {
            if let Some(w) = arm(mode, st) {
                st.watch = Some(w);
            }
        }
    }
}

/// Picks the character to copy and asks the creator for it. `None` = not yet.
fn arm(mode: u32, st: &mut State) -> Option<Watch> {
    // A cutscene owns the characters; asking for one there is the fastest way to
    // the kind of crash the 2026-12-10 dump showed.
    if crate::cutscene::active() {
        st.seen_at = None;
        return None;
    }
    let (name, chr_id, from) = match mode {
        1 => {
            let boss = game::boss_state().filter(|b| b.entity > 0)?;
            let chr = boss.chr()?;
            let id = chr.character_id().filter(|&id| id > 0)?;
            let pos = chr.position().filter(|&p| game::sane_pos(p))?;
            // The gauge has to hold still: same entity, two seconds.
            let since = *st.seen_at.get_or_insert_with(Instant::now);
            if since.elapsed() < ARM_AFTER {
                return None;
            }
            (format!("c{id:04}"), id as u32, [pos[0] + OFFSET_X, pos[1], pos[2]])
        }
        2 => {
            if game::load_pending() {
                st.seen_at = None;
                return None;
            }
            let pos = game::player().and_then(|p| p.position()).filter(|&p| game::sane_pos(p))?;
            let since = *st.seen_at.get_or_insert_with(Instant::now);
            if since.elapsed() < ARM_AFTER {
                return None;
            }
            ("c1010".to_owned(), 1010u32, [pos[0] + OFFSET_X, pos[1], pos[2]])
        }
        _ => return None,
    };
    if st.tried_at.is_some_and(|t| t.elapsed() < RETRY_AFTER) {
        return None;
    }
    st.tried_at = Some(Instant::now());
    crash::breadcrumb("dup probe request");
    match rtti::request_spawn(&name, chr_id, from) {
        Ok(req) => {
            log::line(&format!(
                "dup: asked the creator for {name} (chr id {chr_id}) at [{:.1}, {:.1}, {:.1}]",
                from[0], from[1], from[2]
            ));
            Some(Watch {
                req,
                frame: 0,
                from,
                chr: None,
                hp0: None,
                far: 0.0,
                throws: 0,
                throwing: false,
            })
        }
        Err(e) => {
            log::line(&format!("dup: {name} not requested: {e} (retrying in {} s)", RETRY_AFTER.as_secs()));
            None
        }
    }
}

/// Drives the watch. `true` = this run's experiment is over.
fn drive(w: &mut Watch) -> bool {
    w.frame += 1;
    let Some(chr) = w.chr else {
        if ASK_AT.contains(&w.frame)
            && let Some(p) = rtti::watch_spawn(&w.req, w.frame)
        {
            let chr = Chr(p);
            w.chr = Some(chr);
            w.hp0 = chr.hp();
            log::line(&format!(
                "dup: CREATED ChrIns {p:#x} chr id {:?} entity {:?} hp {:?} pos {:?} (asked for {:?})",
                chr.character_id(),
                chr.entity_id(),
                w.hp0,
                chr.position(),
                w.from
            ));
        } else if w.frame >= CREATE_FRAMES {
            log::line(&format!(
                "dup: SUMMARY nothing created in {CREATE_FRAMES} frames, step {:?} — the creator did not produce a character",
                rtti::creator_step()
            ));
            return true;
        }
        return false;
    };

    if let Some(p) = chr.position() {
        w.far = w.far.max(game::distance(p, w.from));
    }
    let throwing = enemies::throw_active(chr);
    if throwing && !w.throwing {
        w.throws += 1;
    }
    w.throwing = throwing;

    if w.frame % LOG_EVERY == 0 || w.frame >= WATCH_FRAMES {
        log::line(&format!(
            "dup: frame {} moved {:.1} m, throws {}, hp {:?} -> {:?}, entity {:?}, gauge now {:?}",
            w.frame,
            w.far,
            w.throws,
            w.hp0,
            chr.hp(),
            chr.entity_id(),
            game::boss_state().map(|b| b.entity)
        ));
    }
    if w.frame >= WATCH_FRAMES {
        log::line(&format!(
            "dup: SUMMARY moved {:.1} m, throws {}, hp {:?} -> {:?}, entity {:?} — {}",
            w.far,
            w.throws,
            w.hp0,
            chr.hp(),
            chr.entity_id(),
            verdict(w.far, w.throws)
        ));
        return true;
    }
    false
}

/// The one line the whole experiment exists for.
fn verdict(far: f32, throws: u32) -> &'static str {
    if throws > 0 {
        "it attacks, so a copied boss can fight with no EMEVD behind it"
    } else if far >= MOVED_MIN {
        "it walks but never attacked, so the AI is up and the attacks are not"
    } else {
        "it never moved, so without EMEVD a copied boss is a puppet"
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_copy_that_stands_still_is_a_puppet() {
        assert!(verdict(0.0, 0).contains("never moved"));
        assert!(verdict(MOVED_MIN - 0.01, 0).contains("never moved"));
    }

    #[test]
    fn a_copy_that_walks_has_ai_but_no_attacks() {
        assert!(verdict(MOVED_MIN, 0).contains("walks but never attacked"));
        assert!(verdict(12.0, 0).contains("walks but never attacked"));
    }

    #[test]
    fn a_copy_that_throws_can_fight() {
        assert!(verdict(0.0, 1).contains("it attacks"));
        assert!(verdict(9.0, 4).contains("it attacks"));
    }
}
