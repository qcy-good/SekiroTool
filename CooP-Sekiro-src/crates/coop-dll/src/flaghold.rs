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

/// Any of the fight's last bodies still standing (`hp > 0`)? `None` = all dead or not here.
/// Pure, for the tests; the live read is `alive_body`.
fn standing_body(bodies: &[(i32, Option<i32>)]) -> Option<(i32, i32)> {
    bodies.iter().find_map(|&(e, hp)| hp.filter(|&h| h > 0).map(|h| (e, h)))
}

/// A learned stand-in of a duplication pack still counts as standing. v1.3.7.28:
/// once its lives are 0 and HP is clamped to 1 it is a finished copy, not a standing
/// body (live 2026-12-19: host's 1400474 stayed at HP 1 / lives 0 while the client's
/// copy was HP 0, so 9303 was held and then dropped by the victory-warp loading
/// screen; the host got the forwarded items but never ran the native boss-defeat
/// flow, so Bloodsmoke Ninjutsu stayed locked). A stand-in with lives left, or with
/// HP > 1, still holds the flag; the fight's final bodies keep their old rule.
fn stand_in_standing(hp: Option<i32>, lives: Option<i32>) -> Option<i32> {
    let hp = hp?;
    if hp <= 0 {
        return None;
    }
    if lives.is_some_and(|l| l <= 0) && hp <= 1 {
        return None;
    }
    Some(hp)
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
    // v1.3.7.33: the fight's last bodies get the same HP-1 / lives-0 finished-copy rule as
    // stand-ins. Live 2026-12-19 20:55: host's final entity 1110801 was at HP 1 / lives 0
    // (the client's deathblow had landed and the body was the finished corpse) while the
    // client's defeat flag 9303 arrived; `standing_body` only looked at HP > 0 and held
    // 9303, then the 20 s spectate victory warp loaded a new screen and dropped it, so
    // the host paid the forwarded items but never ran the native boss-defeat script
    // (Bloodsmoke Ninjutsu stayed locked). Apply stand_in_standing to final entities too.
    let mut bodies: Vec<(i32, Option<i32>)> = enc
        .final_entities
        .iter()
        .map(|&e| {
            let c = crate::game::chr_by_entity_id(e);
            let hp = c.and_then(|c| c.hp());
            let lives = c.and_then(crate::posture::lives);
            (e, stand_in_standing(hp, lives))
        })
        .collect();
    for (copy, e) in bosses::stand_ins() {
        if std::ptr::eq(e, enc)
            && let Some(c) = crate::game::chr_by_entity_id(copy)
        {
            let hp = c.hp();
            let lives = crate::posture::lives(c);
            if let Some(h) = stand_in_standing(hp, lives) {
                bodies.push((copy, Some(h)));
            }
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
        assert_eq!(standing_body(&[(1000810, Some(1))]), Some((1000810, 1)));
        assert_eq!(standing_body(&[(1000810, Some(4582))]), Some((1000810, 4582)));
    }

    #[test]
    fn a_dead_or_absent_body_lets_the_flag_through() {
        // Killed here.
        assert_eq!(standing_body(&[(1000810, Some(0))]), None);
        assert_eq!(standing_body(&[(1000810, Some(-1))]), None);
        // Not in this world: the friend's kill of the same boss in another map is real.
        assert_eq!(standing_body(&[(1000810, None)]), None);
        // An empty list is the same answer (nothing of ours stands).
        assert_eq!(standing_body(&[]), None);
        // One dead body does not hide the next standing one.
        assert_eq!(standing_body(&[(1000800, Some(0)), (1000810, Some(12))]), Some((1000810, 12)));
    }

    #[test]
    fn a_finished_stand_in_does_not_hold_the_flag() {
        // v1.3.7.28: the copy's lives ran out and its HP is clamped to 1.
        assert_eq!(stand_in_standing(Some(1), Some(0)), None);
        assert_eq!(stand_in_standing(Some(1), Some(-1)), None);
        // Still fighting (lives left), or dormant with more than 1 HP: still a body.
        assert_eq!(stand_in_standing(Some(1), Some(1)), Some(1));
        assert_eq!(stand_in_standing(Some(2397), Some(0)), Some(2397));
        assert_eq!(stand_in_standing(Some(1), None), Some(1));
        // HP 0 or gone: not standing.
        assert_eq!(stand_in_standing(Some(0), Some(1)), None);
        assert_eq!(stand_in_standing(None, Some(1)), None);
    }
}
