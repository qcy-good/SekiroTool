//! Multi-phase boss table and the classification of "a boss entity went away" signals
//! (docs/SPEC-BOSS-PHASES.md, 2026-10-24, research pass).
//!
//! EMEVD calls HandleBossDefeat (HBD, `0x689260`) once per boss after the LAST phase, with
//! the encounter's main entity (not the chr that died). Exception: Emma fires an HBD before
//! Isshin Ashina in the same encounter. Our fallbacks that treated "the phase entity is dead /
//! gone" as the kill (gauge off, `recent_gauge`, spectate's `boss_dead`) ask `classify` /
//! `encounter_of` here instead. Pure, unit tested. Minibosses are not in the table: they keep
//! the v7.10 mini path (no HBD; dead at gauge off = defeated).
//!
//! Marks: [VERIFIED] = from the EMEVD dump (thefifthmatt SoulsRandomizers, SoulSplitter);
//! [ARV] = research only, no live log yet; [LIVE] still open: Guardian Ape gauge + 11700800
//! at the fake death, Sword Saint gauge-off gap, Monkeys gauge entity, Headless Ape gauges.

/// One boss fight (all its phases / helpers).
pub struct Encounter {
    pub name: &'static str,
    /// Every entity of the fight, phase order, helpers included.
    pub entities: &'static [i32],
    /// Entities that can still be the fight's last (their going away may be the kill).
    pub final_entities: &'static [i32],
    /// The entity the last HBD names (0 = none).
    pub hbd_final: i32,
    /// Entities whose HBD is only a phase end (Emma).
    pub hbd_intermediate: &'static [i32],
    pub defeat_flag: u32,
    /// A flag the game sets when the boss's defeat presentation / warp cutscene
    /// has been watched. Restoring only `defeat_flag` can replay that cutscene
    /// on the next area entry (Lady Butterfly 11105999 warps to the temple), so
    /// the own-world restore writes this together with the defeat flag.
    pub victory_flag: u32,
    pub phase_flags: &'static [u32],
    /// Scripted loss (tutorial Genichiro): no spectating.
    pub scripted_loss: bool,
    /// True for dream/illusion-realm encounters that warp the victor out of the arena on defeat
    /// (Folding Screen Monkeys, Divine Dragon), so spectating players follow to the victor's block
    /// instead of returning to the pre-warp death spot.
    #[allow(dead_code)]
    pub no_arena_return: bool,
}

pub static ENCOUNTERS: &[Encounter] = &[
    // [VERIFIED] 1000800 -> 1000810 (event 11005812: gauge moves to 1000810); final deathblow
    // on 1000810 sets 11000800, 5.33 s later HBD(1000800) + 9302.
    Encounter {
        name: "Lady Butterfly",
        entities: &[1000800, 1000810],
        final_entities: &[1000810],
        hbd_final: 1000800,
        hbd_intermediate: &[],
        defeat_flag: 9302,
        victory_flag: 11105999,
        phase_flags: &[11005802, 11005812, 11005641],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED]
    Encounter {
        name: "Gyoubu",
        entities: &[1100800],
        final_entities: &[1100800],
        hbd_final: 1100800,
        hbd_intermediate: &[],
        defeat_flag: 9301,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED]
    Encounter {
        name: "Genichiro (castle)",
        entities: &[1110800, 1110801],
        final_entities: &[1110801],
        hbd_final: 1110801,
        hbd_intermediate: &[],
        defeat_flag: 9303,
        victory_flag: 0,
        phase_flags: &[11115803, 11115802],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] scripted loss, no HBD.
    Encounter {
        name: "Tutorial Genichiro",
        entities: &[1120800],
        final_entities: &[1120800],
        hbd_final: 0,
        hbd_intermediate: &[],
        defeat_flag: 11120801,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: true,
        no_arena_return: false,
    },
    // [VERIFIED] same entity, 2 phases.
    Encounter {
        name: "Great Shinobi Owl",
        entities: &[1110850],
        final_entities: &[1110850],
        hbd_final: 1110850,
        hbd_intermediate: &[],
        defeat_flag: 9308,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] ONE encounter: Emma's HBD (9315) is intermediate, Isshin Ashina's is final.
    Encounter {
        name: "Emma / Isshin Ashina",
        entities: &[1110900, 1110920],
        final_entities: &[1110920],
        hbd_final: 1110920,
        hbd_intermediate: &[1110900],
        defeat_flag: 9316,
        victory_flag: 0,
        phase_flags: &[9315, 11110900],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] Genichiro's end sets 9311, 6811, 11120830 without HBD; gauge-off gap [ARV].
    Encounter {
        name: "Sword Saint Isshin",
        entities: &[1120830, 1120860],
        final_entities: &[1120860],
        hbd_final: 1120860,
        hbd_intermediate: &[],
        defeat_flag: 9312,
        victory_flag: 0,
        phase_flags: &[9311, 6811, 11120830],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED]
    Encounter {
        name: "Corrupted Monk",
        entities: &[1500800],
        final_entities: &[1500800],
        hbd_final: 1500800,
        hbd_intermediate: &[],
        defeat_flag: 9306,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] HBD after the headless phase. Never list 11700800: it may be set at the fake
    // death [ARV]. Helper 1700801.
    Encounter {
        name: "Guardian Ape",
        entities: &[1700800, 1700801],
        final_entities: &[1700800],
        hbd_final: 1700800,
        hbd_intermediate: &[],
        defeat_flag: 9304,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] entities, [ARV] two gauges (second ape 1700852).
    Encounter {
        name: "Headless Ape",
        entities: &[1700850, 1700852, 1700851],
        final_entities: &[1700850, 1700852, 1700851],
        hbd_final: 1700850,
        hbd_intermediate: &[],
        defeat_flag: 9307,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] monkey "deaths" are captures; the gauge holder 2000800 is the last entity [ARV].
    Encounter {
        name: "Folding Screen Monkeys",
        entities: &[2000801, 2000802, 2000803, 2000804, 2000800],
        final_entities: &[2000800],
        hbd_final: 2000800,
        hbd_intermediate: &[],
        defeat_flag: 9305,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: true,
    },
    // [VERIFIED]
    Encounter {
        name: "Owl (Father)",
        entities: &[1000900, 1000901],
        final_entities: &[1000900],
        hbd_final: 1000900,
        hbd_intermediate: &[],
        defeat_flag: 9317,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] 3 phases, same entity.
    Encounter {
        name: "Demon of Hatred",
        entities: &[1100900],
        final_entities: &[1100900],
        hbd_final: 1100900,
        hbd_intermediate: &[],
        defeat_flag: 9313,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] 3 lives, illusions 2500851/853/854.
    Encounter {
        name: "True Corrupted Monk",
        entities: &[2500850, 2500851, 2500853, 2500854],
        final_entities: &[2500850],
        hbd_final: 2500850,
        hbd_intermediate: &[],
        defeat_flag: 9309,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: false,
    },
    // [VERIFIED] scripted.
    Encounter {
        name: "Divine Dragon",
        entities: &[2500800],
        final_entities: &[2500800],
        hbd_final: 2500800,
        hbd_intermediate: &[],
        defeat_flag: 9310,
        victory_flag: 0,
        phase_flags: &[],
        scripted_loss: false,
        no_arena_return: true,
    },
];

/// Same table row.
pub fn same_encounter(a: &Encounter, b: &Encounter) -> bool {
    std::ptr::eq(a, b)
}

/// Stand-ins learned at run time: a duplication mod (`双倍敌人`) puts extra entities
/// next to a table boss, gives them no EMEVD and no defeat flag of their own, and the
/// game hands them the boss gauge. They are part of the same fight but can never end
/// it. Learned from the live gauge (`bossrules.rs::note_stand_in`), so no mod's entity
/// ids are hard-coded here; cleared on every loading screen.
static STAND_INS: std::sync::Mutex<Vec<(i32, &'static Encounter)>> = std::sync::Mutex::new(Vec::new());

/// How many stand-ins are learned. The table lookups run per enemy per frame
/// (`enemies.rs`), so the common case (none) must not touch the mutex.
static STAND_IN_N: std::sync::atomic::AtomicUsize = std::sync::atomic::AtomicUsize::new(0);

/// Enough for one copy of every table boss.
const STAND_IN_CAP: usize = 64;

/// `entity` is a learned stand-in, not a table entity.
pub fn is_stand_in(entity: i32) -> bool {
    entity > 0
        && STAND_IN_N.load(std::sync::atomic::Ordering::Relaxed) > 0
        && STAND_INS.lock().is_ok_and(|s| s.iter().any(|(id, _)| *id == entity))
}

/// Records that `copy` stands in for `enc`'s boss. False = not needed / table full.
pub fn learn_stand_in(copy: i32, enc: &'static Encounter) -> bool {
    if copy <= 0 || enc.entities.contains(&copy) {
        return false;
    }
    let Ok(mut s) = STAND_INS.lock() else { return false };
    if s.iter().any(|(id, _)| *id == copy) || s.len() >= STAND_IN_CAP {
        return false;
    }
    s.push((copy, enc));
    STAND_IN_N.store(s.len(), std::sync::atomic::Ordering::Relaxed);
    true
}

/// A loading screen (or a test) forgets every stand-in: the entities are gone.
pub fn clear_stand_ins() {
    STAND_IN_N.store(0, std::sync::atomic::Ordering::Relaxed);
    if let Ok(mut s) = STAND_INS.lock() {
        s.clear();
    }
}

/// A copy of the learned stand-ins, for logging (never called per frame).
pub fn stand_ins() -> Vec<(i32, &'static Encounter)> {
    STAND_INS.lock().map(|s| s.clone()).unwrap_or_default()
}

/// The table encounter containing a table entity id (not learned stand-ins).
pub fn encounter_by_body(entity: i32) -> Option<&'static Encounter> {
    if entity <= 0 {
        return None;
    }
    ENCOUNTERS.iter().find(|e| e.entities.contains(&entity))
}

/// The encounter `entity` belongs to (any member, helpers and learned stand-ins included).
pub fn encounter_of(entity: i32) -> Option<&'static Encounter> {
    if entity <= 0 {
        return None;
    }
    if let Some(enc) = ENCOUNTERS.iter().find(|e| e.entities.contains(&entity)) {
        return Some(enc);
    }
    if STAND_IN_N.load(std::sync::atomic::Ordering::Relaxed) == 0 {
        return None;
    }
    STAND_INS.lock().ok().and_then(|s| s.iter().find(|(id, _)| *id == entity).map(|(_, e)| *e))
}

/// What the game showed us.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Sig {
    /// HandleBossDefeat(entity).
    Hbd(i32),
    /// The boss gauge went away from `entity`.
    GaugeOff { entity: i32, chr_dead_or_gone: bool },
    /// The gauge moved from one entity to another (-1 = none known).
    GaugeSwitch { from: i32, to: i32 },
    /// An event flag turned on.
    FlagOn(u32),
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Verdict {
    /// The fight is won (the entity the friend is told about).
    Defeated(i32),
    /// A phase is over, the fight goes on.
    PhaseEnd,
    /// Nothing ended (gauge moved, or the final phase's death awaits its HBD).
    FightGoesOn,
    /// A miniboss (not in the table) died.
    MiniDefeated,
    /// The boss is alive and its gauge left: a retreat.
    Retreat,
    Unknown,
}

/// The encounter whose defeat flag is `id` (every table row's flag is its own).
pub fn encounter_by_defeat_flag(id: u32) -> Option<&'static Encounter> {
    if id == 0 {
        return None;
    }
    ENCOUNTERS.iter().find(|e| e.defeat_flag == id)
}

/// `flag_on`: the live event flags (tests pass a closure).
pub fn classify(sig: Sig, flag_on: &dyn Fn(u32) -> bool) -> Verdict {
    match sig {
        Sig::Hbd(e) => match encounter_of(e) {
            Some(enc) if enc.hbd_intermediate.contains(&e) => Verdict::PhaseEnd,
            // A duplication mod's stand-in has no events of its own: an HBD naming it is
            // not the fight ending. The table boss's HBD or the defeat flag says that.
            Some(_) if is_stand_in(e) => Verdict::PhaseEnd,
            // The final entity, a boss not in the table, or another member of a table boss
            // (not expected): the old behaviour, a defeat.
            _ => Verdict::Defeated(e),
        },
        Sig::FlagOn(f) => {
            if let Some(enc) = encounter_by_defeat_flag(f) {
                Verdict::Defeated(final_entity(enc))
            } else if ENCOUNTERS.iter().any(|e| e.phase_flags.contains(&f)) {
                Verdict::PhaseEnd
            } else {
                Verdict::Unknown
            }
        }
        Sig::GaugeOff { entity, chr_dead_or_gone } => match encounter_of(entity) {
            None if chr_dead_or_gone => Verdict::MiniDefeated,
            None => Verdict::Retreat,
            Some(enc) if flag_on(enc.defeat_flag) => Verdict::Defeated(final_entity(enc)),
            Some(enc) if !enc.final_entities.contains(&entity) => Verdict::PhaseEnd,
            // The last phase died: its HBD follows within ~7 s.
            Some(_) if chr_dead_or_gone => Verdict::FightGoesOn,
            Some(_) => Verdict::Retreat,
        },
        Sig::GaugeSwitch { from, to } => {
            if from <= 0 || to <= 0 {
                return Verdict::FightGoesOn;
            }
            match (encounter_of(from), encounter_of(to)) {
                (Some(a), Some(b)) if same_encounter(a, b) => Verdict::FightGoesOn,
                _ => Verdict::Unknown,
            }
        }
    }
}

/// The entity a defeat of `enc` is reported with.
pub fn final_entity(enc: &Encounter) -> i32 {
    if enc.hbd_final > 0 { enc.hbd_final } else { enc.entities[0] }
}

/// For a multi-phase boss's second entity (`1000810`, `1110801`, `1110920`, `1120860`), returns the
/// prior phase entity id (`1000800`, `1110800`, `1110900`, `1120830`).
pub fn prior_phase_of(entity: i32) -> Option<i32> {
    encounter_of(entity).and_then(|e| {
        (!e.phase_flags.is_empty() && e.final_entities.contains(&entity))
            .then(|| e.entities.first().copied())
            .flatten()
            .filter(|&p| p != entity)
    })
}

/// True for Folding Screen Monkeys' invisible controller (`2000800`) and monkey targets
/// (`2000801..=2000804`, including the Invisible Monkey `2000804`) whose Draw bit must not be
/// forced on blindly.
pub fn is_invisible_gauge_or_monkey(entity: i32) -> bool {
    matches!(entity, 2000800..=2000804)
}

/// Known single-life miniboss entity IDs (`NPC_DEATHBLOWS == 1`).
pub fn is_known_single_life_miniboss(entity: i32) -> bool {
    matches!(entity, 1110440 | 2500570 | 2000400 | 2500406 | 1110660 | 2500550 | 2500551)
}

/// True when `entity` belongs to a main boss encounter or is a known single-life miniboss.
pub fn is_boss_or_miniboss_entity(entity: i32) -> bool {
    encounter_of(entity).is_some() || is_known_single_life_miniboss(entity)
}

/// Returns the primary boss entity for pre-loaded Phase-2 companions, illusions, or helpers
/// that sit dormant off-arena / at full HP during Phase 1.
pub fn phase2_companion_of(entity: i32) -> Option<i32> {
    match entity {
        1700852 | 1700851 => Some(1700850),
        1000901 => Some(1000900),
        2500851 | 2500853 | 2500854 => Some(2500850),
        1700801 => Some(1700800),
        _ => None,
    }
}

/// Pure predicate: `entity` is a dormant Phase-2 companion/illusion whose primary boss still
/// has all starting lives intact (`primary_full_lives`) and whose own entity is untouched.
pub fn is_dormant_companion(entity: i32, active_gauge: Option<i32>, primary_full_lives: bool, self_untouched: bool) -> bool {
    phase2_companion_of(entity).is_some() && active_gauge != Some(entity) && primary_full_lives && self_untouched
}

/// Pure predicate: `entity` is a pre-loaded later phase whose prior phase is still alive and whose
/// own boss gauge is not active yet (e.g. Lady Butterfly `1000810` hidden under the floor during P1).
pub fn is_dormant_phase(entity: i32, active_gauge: Option<i32>, prior_alive: bool) -> bool {
    prior_phase_of(entity).is_some() && active_gauge != Some(entity) && prior_alive
}

static PEER_ACTIVE_BOSSES: [std::sync::atomic::AtomicI32; 4] =
    [const { std::sync::atomic::AtomicI32::new(0) }; 4];

/// Publishes up to 4 active boss entity IDs currently fought by connected peers so
/// `dormant_phase_now` never treats an active peer boss (e.g. Phase-2 Way of Tomoe) as dormant.
pub fn set_peer_active_bosses(entities: &[i32]) {
    use std::sync::atomic::Ordering;
    let mut i = 0;
    for &ent in entities {
        if ent > 0 && i < PEER_ACTIVE_BOSSES.len() {
            PEER_ACTIVE_BOSSES[i].store(ent, Ordering::Release);
            i += 1;
        }
    }
    while i < PEER_ACTIVE_BOSSES.len() {
        PEER_ACTIVE_BOSSES[i].store(0, Ordering::Release);
        i += 1;
    }
}

/// True when any connected peer is currently reporting `entity` as an active boss.
pub fn is_peer_active_boss(entity: i32) -> bool {
    entity > 0
        && PEER_ACTIVE_BOSSES
            .iter()
            .any(|a| a.load(std::sync::atomic::Ordering::Acquire) == entity)
}

/// Live query: whether `entity` is currently a dormant later-phase boss (`1000810`, `1110801`,
/// `1110920`, `1120860`) or a dormant Phase-2 companion/illusion (`1700852`, `1000901`, `2500851`..`854`).
/// Learned stand-ins return false here: their dormancy is judged per body in bossrules.rs.
pub fn dormant_phase_now(entity: i32) -> bool {
    let prior = prior_phase_of(entity);
    let companion = phase2_companion_of(entity);
    if prior.is_none() && companion.is_none() {
        return false;
    }
    if is_peer_active_boss(entity) {
        return false;
    }
    let gauge = crate::game::boss_state().map(|b| b.entity);
    if let Some(prior) = prior {
        let prior_alive = crate::game::chr_by_entity_id(prior)
            .and_then(|c| c.hp())
            .is_some_and(|hp| hp > 0);
        return is_dormant_phase(entity, gauge, prior_alive);
    }
    if let Some(primary) = companion {
        let primary_full_lives = crate::game::chr_by_entity_id(primary).is_some_and(|c| {
            let lives0 = crate::livesync::lives0_of(c);
            let lives = crate::livesync::read_data(c).map(|d| d.4);
            lives0 >= 2 && lives.is_some_and(|l| l >= lives0)
        });
        let self_untouched = crate::game::chr_by_entity_id(entity).is_none_or(|c| {
            crate::livesync::read_data(c).is_none_or(|(_, hp, max_hp, _, _)| max_hp <= 0 || hp >= max_hp)
        });
        return is_dormant_companion(entity, gauge, primary_full_lives, self_untouched);
    }
    false
}

#[cfg(test)]
mod tests {
    use super::*;

    fn none(_: u32) -> bool {
        false
    }

    #[test]
    fn butterfly_hbd_defeats_and_the_gauge_switch_goes_on() {
        assert_eq!(classify(Sig::Hbd(1000800), &none), Verdict::Defeated(1000800));
        assert_eq!(classify(Sig::GaugeSwitch { from: 1000800, to: 1000810 }, &none), Verdict::FightGoesOn);
        // A gauge going to or from nothing known is the same fight.
        assert_eq!(classify(Sig::GaugeSwitch { from: 1000800, to: -1 }, &none), Verdict::FightGoesOn);
        assert_eq!(classify(Sig::GaugeSwitch { from: -1, to: 1000810 }, &none), Verdict::FightGoesOn);
    }

    #[test]
    fn sword_saint_genichiro_end_is_a_phase_end() {
        // Gauge off on Genichiro with 9312 off: phase end, not a kill.
        assert_eq!(
            classify(Sig::GaugeOff { entity: 1120830, chr_dead_or_gone: true }, &none),
            Verdict::PhaseEnd
        );
        assert_eq!(classify(Sig::FlagOn(9311), &none), Verdict::PhaseEnd);
        assert_eq!(classify(Sig::FlagOn(9312), &none), Verdict::Defeated(1120860));
    }

    #[test]
    fn emma_hbd_is_intermediate_isshin_final() {
        assert_eq!(classify(Sig::Hbd(1110900), &none), Verdict::PhaseEnd);
        assert_eq!(classify(Sig::Hbd(1110920), &none), Verdict::Defeated(1110920));
        assert_eq!(encounter_of(1110900).map(|e| e.name), encounter_of(1110920).map(|e| e.name));
    }

    #[test]
    fn genichiro_castle_phase_one_gone_is_a_phase_end() {
        assert_eq!(
            classify(Sig::GaugeOff { entity: 1110800, chr_dead_or_gone: true }, &none),
            Verdict::PhaseEnd
        );
    }

    #[test]
    fn guardian_ape_fake_death_waits_for_the_defeat_flag() {
        let off = |f: u32| f != 9304;
        let on = |_: u32| true;
        let sig = Sig::GaugeOff { entity: 1700800, chr_dead_or_gone: true };
        assert_eq!(classify(sig, &off), Verdict::FightGoesOn);
        assert_eq!(classify(sig, &on), Verdict::Defeated(1700800));
        // Alive and the gauge left: a retreat.
        assert_eq!(classify(Sig::GaugeOff { entity: 1700800, chr_dead_or_gone: false }, &off), Verdict::Retreat);
        // 11700800 may be set at the fake death: not a signal.
        assert_eq!(classify(Sig::FlagOn(11700800), &none), Verdict::Unknown);
    }

    #[test]
    fn monkeys_captures_are_phase_ends() {
        assert_eq!(
            classify(Sig::GaugeOff { entity: 2000802, chr_dead_or_gone: true }, &none),
            Verdict::PhaseEnd
        );
    }

    #[test]
    fn minibosses_keep_the_v710_path() {
        assert_eq!(
            classify(Sig::GaugeOff { entity: 1000999, chr_dead_or_gone: true }, &none),
            Verdict::MiniDefeated
        );
        assert_eq!(classify(Sig::GaugeOff { entity: 1000999, chr_dead_or_gone: false }, &none), Verdict::Retreat);
        assert_eq!(classify(Sig::Hbd(1000999), &none), Verdict::Defeated(1000999));
    }

    #[test]
    fn helpers_belong_to_their_encounter() {
        let a = encounter_of(1700852).unwrap();
        let b = encounter_of(1700850).unwrap();
        assert!(same_encounter(a, b));
        assert!(same_encounter(encounter_of(1700801).unwrap(), encounter_of(1700800).unwrap()));
        assert!(encounter_of(0).is_none() && encounter_of(-1).is_none());
    }

    #[test]
    fn the_table_is_consistent() {
        for e in ENCOUNTERS {
            assert!(!e.entities.is_empty(), "{}", e.name);
            assert!(e.final_entities.iter().all(|f| e.entities.contains(f)), "{}", e.name);
            assert!(e.hbd_intermediate.iter().all(|f| e.entities.contains(f)), "{}", e.name);
            for &m in e.entities {
                assert!(same_encounter(encounter_of(m).unwrap(), e), "{} entity {m} shared", e.name);
            }
        }
        assert!(encounter_of(1120800).is_some_and(|e| e.scripted_loss));
    }

    #[test]
    fn defeat_flags_point_at_their_own_encounter() {
        assert_eq!(encounter_by_defeat_flag(9302).map(|e| e.name), Some("Lady Butterfly"));
        assert_eq!(encounter_by_defeat_flag(9302).map(|e| e.victory_flag), Some(11105999));
        assert_eq!(encounter_by_defeat_flag(9303).map(|e| e.name), Some("Genichiro (castle)"));
        assert!(encounter_by_defeat_flag(0).is_none());
        assert!(encounter_by_defeat_flag(9_999).is_none());
        // No two rows share a flag, or flaghold could wait on the wrong fight.
        for e in ENCOUNTERS.iter().filter(|e| e.defeat_flag != 0) {
            assert!(same_encounter(encounter_by_defeat_flag(e.defeat_flag).unwrap(), e), "{}", e.name);
        }
    }

    #[test]
    fn no_arena_return_marks_only_monkeys_and_divine_dragon() {
        assert_eq!(encounter_of(2000800).map(|e| e.no_arena_return), Some(true));
        assert_eq!(encounter_of(2000801).map(|e| e.no_arena_return), Some(true));
        assert_eq!(encounter_of(2500800).map(|e| e.no_arena_return), Some(true));
        for e_id in [1100800, 1110801, 1120860, 1100900, 1000810, 1700800, 2500850] {
            assert_eq!(encounter_of(e_id).map(|e| e.no_arena_return), Some(false), "boss {e_id}");
        }
    }

    /// A `双倍敌人` copy: the game hands it the gauge, it has no events and no flag of
    /// its own. Learned from the live switch, it joins the fight but can never end it.
    #[test]
    fn encounter_by_body_finds_table_entities_only() {
        let butterfly = encounter_of(1000800).unwrap();
        assert!(std::ptr::eq(encounter_by_body(1000800).unwrap(), butterfly));
        assert!(encounter_by_body(1110801).is_some());
        assert!(encounter_by_body(9_999_992).is_none());
        assert!(encounter_by_body(0).is_none());
    }

    #[test]
    fn a_learned_stand_in_is_the_same_fight_and_cannot_end_it() {
        // An id no other test uses (the table is global across the test threads).
        let copy = 9_999_991;
        assert!(encounter_of(copy).is_none() && !is_stand_in(copy));
        let butterfly = encounter_of(1000800).unwrap();
        assert!(learn_stand_in(copy, butterfly));
        assert!(is_stand_in(copy));
        assert!(same_encounter(encounter_of(copy).unwrap(), butterfly));
        // The gauge jumping to the copy is the same fight, not a new boss.
        assert_eq!(classify(Sig::GaugeSwitch { from: 1000800, to: copy }, &none), Verdict::FightGoesOn);
        // The copy dying is a phase of the table fight, never the kill.
        assert_eq!(classify(Sig::GaugeOff { entity: copy, chr_dead_or_gone: true }, &none), Verdict::PhaseEnd);
        assert_eq!(classify(Sig::Hbd(copy), &none), Verdict::PhaseEnd);
        // Only the defeat flag / the table entity ends it, reported with the table entity.
        assert_eq!(
            classify(Sig::GaugeOff { entity: copy, chr_dead_or_gone: true }, &|f| f == 9302),
            Verdict::Defeated(1000800)
        );
        // Learning twice is a no-op, and a table entity is never a stand-in.
        assert!(!learn_stand_in(copy, butterfly));
        assert!(!learn_stand_in(1000810, butterfly));
        clear_stand_ins();
        assert!(encounter_of(copy).is_none() && !is_stand_in(copy));
    }
}
