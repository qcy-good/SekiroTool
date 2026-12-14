//! A duplication mod's copy runs the boss's own end events, so the boss defeat flag (9302 …)
//! can arrive while our real last body still stands. Writing that flag into our world makes
//! the game itself end the fight and pay the reward: live 2026-12-10 01:55:45, the client
//! applied 9302 at HP 1 and paid lot 2030 eleven seconds before the boss died. The judgement
//! gate (`bossrules.rs::pump_flags`) only stops US from calling the fight over; the game runs
//! its own script off the flag. So the flag itself waits here:
//!
//! * our own such write is not sent to a peer (`hold_send`), and
//! * a peer's such flag is not applied until our own body is dead (`hold_from_peer`, `due`).
//!
//! The decision reuses the same `standing_body` rule as the judgement gate: any body of that
//! fight that is loaded with `hp > 0` holds the flag — the last ones (`final_entities`) and the
//! learned stand-ins a duplication pack adds (`1400132` next to Lady Butterfly's P2); a body
//! that is dead or not in this world (a kill from another map) lets it through.

use std::sync::Mutex;
use std::sync::atomic::{AtomicU32, Ordering};
use std::time::{Duration, Instant};

use crate::bosses::{self, Encounter};

/// A held flag goes at the latest after this long: a body that never dies must not swallow it.
const HOLD_MAX: Duration = Duration::from_secs(60);

/// Enough for every table boss's flag at once.
const CAP: usize = 32;

struct Held {
    id: u32,
    on: bool,
    since: Instant,
    enc: &'static Encounter,
}

static HELD: Mutex<Vec<Held>> = Mutex::new(Vec::new());

static SEND_HELD: AtomicU32 = AtomicU32::new(0);
static PEER_HELD: AtomicU32 = AtomicU32::new(0);
static APPLIED_LATE: AtomicU32 = AtomicU32::new(0);
static DROPPED: AtomicU32 = AtomicU32::new(0);

/// Any of the fight's bodies still up (`bosses::body_up`)? `None` = all dead or not here.
/// Pure, for the tests; the live read is `alive_body`.
fn standing_body(bodies: &[(i32, Option<i32>, Option<i32>)]) -> Option<(i32, i32)> {
    bodies.iter().find_map(|&(e, hp, lives)| bosses::body_up(hp, lives).then_some((e, hp.unwrap_or(1))))
}

fn alive_body(enc: &'static Encounter) -> Option<(i32, i32)> {
    // No world of our own (title, loading, tests): nothing of ours stands.
    if crate::game::player().is_none() {
        return None;
    }
    // The fight is not over while ANY of its bodies stands: the last ones and the copies the
    // doubled-enemy pack adds (learned stand-ins, e.g. 1400132 next to Lady Butterfly's P2).
    // Live 2026-12-10 10:59:55: only `final_entities` was counted, so the friend's 9302 came
    // through while our own copy stood at HP 1 and the game paid the reward 9 s before our own
    // fight ended (the banner and gauge-off followed our deathblow at 11:00:10).
    //
    // `body_up` counts a body whose last life was taken as down even at HP 1: the game floors
    // HP there (1.3.18 live, 30 of 30 HP-0 writes came back 1), so an `hp > 0` test called
    // every friend kill "still standing" and held our own defeat flag back forever.
    let read = |e: i32| {
        let chr = crate::game::chr_by_entity_id(e);
        (e, chr.and_then(|c| c.hp()), chr.and_then(crate::posture::lives))
    };
    let mut bodies: Vec<(i32, Option<i32>, Option<i32>)> = enc.final_entities.iter().map(|&e| read(e)).collect();
    for (copy, e) in bosses::stand_ins() {
        if std::ptr::eq(e, enc) {
            bodies.push(read(copy));
        }
    }
    standing_body(&bodies)
}

/// The fight `id` belongs to and the body of ours that is still up, if any.
fn must_wait(id: u32) -> Option<(&'static Encounter, (i32, i32))> {
    let enc = bosses::encounter_by_defeat_flag(id)?;
    let body = alive_body(enc)?;
    Some((enc, body))
}

/// world.rs: our own defeat flag is not sent while our last body still stands (a copy's kill
/// is not the fight ending, and the friend's game would end it there).
pub fn hold_send(id: u32, on: bool) -> bool {
    if !on {
        return false;
    }
    let Some((enc, (body, hp))) = must_wait(id) else { return false };
    let n = SEND_HELD.fetch_add(1, Ordering::Relaxed) + 1;
    if n <= 20 || n % 50 == 0 {
        crate::log::line(&format!(
            "flaghold: our {id} on ({} defeated) not sent: entity {body} is still here at HP {hp}: a copy's kill (#{n})",
            enc.name
        ));
    }
    true
}

/// world.rs: a peer's defeat flag waits here while our last body stands.
pub fn hold_from_peer(id: u32, on: bool) -> bool {
    if !on {
        return false;
    }
    let Some((enc, (body, hp))) = must_wait(id) else { return false };
    let Ok(mut held) = HELD.lock() else { return false };
    held.retain(|e| e.id != id);
    // At the cap the flag goes through: a full list must not block the fight forever.
    if held.len() >= CAP {
        return false;
    }
    held.push(Held { id, on, since: Instant::now(), enc });
    let n = PEER_HELD.fetch_add(1, Ordering::Relaxed) + 1;
    crate::log::line(&format!(
        "flaghold: peer's {id} on ({} defeated) held: our entity {body} is still here at HP {hp}: a copy's kill (#{n})",
        enc.name
    ));
    true
}

/// world.rs, every flush: the held flags that may go now (our body died, or it waited too long).
pub fn due(now: Instant) -> Vec<(u32, bool)> {
    let Ok(mut held) = HELD.lock() else { return Vec::new() };
    if held.is_empty() {
        return Vec::new();
    }
    let mut out: Vec<(u32, bool)> = Vec::new();
    held.retain(|e| {
        if let Some((body, hp)) = alive_body(e.enc) {
            if now.saturating_duration_since(e.since) < HOLD_MAX {
                return true;
            }
            DROPPED.fetch_add(1, Ordering::Relaxed);
            crate::log::line(&format!(
                "flaghold: {} dropped after {} s: entity {body} is still at HP {hp} (a stuck fight must not swallow it)",
                e.id,
                HOLD_MAX.as_secs()
            ));
            return false;
        }
        APPLIED_LATE.fetch_add(1, Ordering::Relaxed);
        crate::log::line(&format!("flaghold: {} applied late: our {} body is dead or gone", e.id, e.enc.name));
        out.push((e.id, e.on));
        false
    });
    out
}

/// A loading screen, a new session or a test forgets the held flags of the world we left.
pub fn clear() {
    let Ok(mut held) = HELD.lock() else { return };
    if !held.is_empty() {
        crate::log::line(&format!(
            "flaghold: {} held flags dropped with the loading screen ({})",
            held.len(),
            totals()
        ));
        held.clear();
    }
}

/// The running totals of this session, logged when the world goes: the counts alone say
/// whether a fight was ever held up, and how it ended.
pub fn totals() -> String {
    format!(
        "not sent {} held {} applied late {} dropped {}",
        SEND_HELD.load(Ordering::Relaxed),
        PEER_HELD.load(Ordering::Relaxed),
        APPLIED_LATE.load(Ordering::Relaxed),
        DROPPED.load(Ordering::Relaxed)
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_loaded_body_with_hp_holds_the_flag() {
        assert_eq!(standing_body(&[(1000810, Some(1), Some(1))]), Some((1000810, 1)));
        assert_eq!(standing_body(&[(1000810, Some(4582), Some(2))]), Some((1000810, 4582)));
        // Lives unreadable: a read fault must not end a fight.
        assert_eq!(standing_body(&[(1000810, Some(1), None)]), Some((1000810, 1)));
    }

    #[test]
    fn a_body_whose_last_life_the_friend_took_lets_the_flag_through() {
        // 1.3.18 live 2026-12-14 22:50:30: the game floors HP at 1, so the friend's kill left
        // the body at HP 1 with lives 0 on both machines, `alive_body` called it standing and
        // the client never sent 9302 (`flaghold: our 9302 on not sent`).
        assert_eq!(standing_body(&[(1000810, Some(1), Some(0))]), None);
        // HP 2 is real health: the body is still part of the fight whatever its lives say.
        assert_eq!(standing_body(&[(1000810, Some(2), Some(0))]), Some((1000810, 2)));
    }

    #[test]
    fn a_dead_or_absent_body_lets_the_flag_through() {
        // Killed here.
        assert_eq!(standing_body(&[(1000810, Some(0), Some(1))]), None);
        assert_eq!(standing_body(&[(1000810, Some(-1), Some(1))]), None);
        // Not in this world: the friend's kill of the same boss in another map is real.
        assert_eq!(standing_body(&[(1000810, None, None)]), None);
        // An empty list is the same answer (nothing of ours stands).
        assert_eq!(standing_body(&[]), None);
        // One dead body does not hide the next standing one.
        assert_eq!(standing_body(&[(1000800, Some(0), Some(0)), (1000810, Some(12), Some(1))]), Some((1000810, 12)));
    }
}
