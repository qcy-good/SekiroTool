//! Minimal append-only file log; no dependencies so Phase 0 stays tiny.
//!
//! One file per game session, named after its local start time (`log-20261215-190030.txt`).
//! A leftover `log.txt` from an older build is renamed to a stamped archive name at start,
//! so every run keeps its own file and old sessions are never mixed or overwritten.

use std::fs::{self, File, OpenOptions};
use std::fmt::Write as _;
use std::io::{Read, Seek, SeekFrom, Write};
use std::path::{Path, PathBuf};
use std::sync::{Mutex, OnceLock};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{SystemTime, UNIX_EPOCH};

fn base_dir() -> PathBuf {
    // Unit tests log to temp: in the real log their lines read as live spectate/warp events.
    #[cfg(test)]
    let base = std::env::temp_dir();
    #[cfg(not(test))]
    let base = crate::settings::data_dir();
    base
}

/// This game session's log file, decided once by `session_header`; the old fixed name
/// until then, so a line written during startup still lands somewhere.
static CURRENT: OnceLock<PathBuf> = OnceLock::new();

fn path() -> PathBuf {
    CURRENT.get().cloned().unwrap_or_else(|| base_dir().join("log.txt"))
}

/// The file this game session writes to, for the test-sync log streamer.
#[cfg(any(test, feature = "testsync"))]
pub fn current_path() -> PathBuf {
    path()
}

/// Local time `yyyyMMdd-HHmmss` of a unix time in a zone `offset` seconds east of UTC.
/// Pure, for the tests.
fn stamp_epoch(epoch: u64, offset: i64) -> String {
    let local = epoch as i64 + offset;
    let days = local.div_euclid(86_400);
    let sec = local.rem_euclid(86_400);
    let (y, m, d) = civil_from_days(days);
    format!("{y:04}{m:02}{d:02}-{:02}{:02}{:02}", sec / 3600, sec / 60 % 60, sec % 60)
}

/// Proleptic Gregorian date of a day number since 1970-01-01 (Howard Hinnant's algorithm).
fn civil_from_days(z: i64) -> (i64, u32, u32) {
    let z = z + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let y = yoe + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = doy - (153 * mp + 2) / 5 + 1;
    let m = if mp < 10 { mp + 3 } else { mp - 9 };
    (if m <= 2 { y + 1 } else { y }, m as u32, d as u32)
}

fn log_name(stamp: &str, n: u32) -> String {
    if n <= 1 { format!("log-{stamp}.txt") } else { format!("log-{stamp}-{n}.txt") }
}

/// A free stamped name in `dir` (`-2`, `-3` … when this second already has a log).
fn unique_path(dir: &Path, stamp: &str) -> PathBuf {
    let mut n = 1;
    loop {
        let p = dir.join(log_name(stamp, n));
        if !p.exists() {
            return p;
        }
        n += 1;
    }
}

/// Epoch of the first `[secs] ==== sekiro-coop session start ====` line of a file, if any.
fn first_session_epoch(p: &Path) -> Option<u64> {
    let mut buf = [0u8; 256];
    let mut f = File::open(p).ok()?;
    let n = f.read(&mut buf).ok()?;
    let text = String::from_utf8_lossy(&buf[..n]);
    let line = text.lines().next()?;
    let inner = line.strip_prefix('[')?;
    let (num, rest) = inner.split_once(']')?;
    rest.contains("==== sekiro-coop session start ====").then(|| num.parse().ok()).flatten()
}

/// Local stamp of a file's modification time, for archiving a `log.txt` with no header.
fn mtime_stamp(p: &Path, offset: i64) -> Option<String> {
    let t = fs::metadata(p).ok()?.modified().ok()?;
    Some(stamp_epoch(t.duration_since(UNIX_EPOCH).ok()?.as_secs(), offset))
}

/// The most recently modified `log-*.txt` in `base`: the previous session, for `previous_end`.
fn previous_log_file(base: &Path) -> Option<PathBuf> {
    let mut best: Option<(SystemTime, PathBuf)> = None;
    for e in fs::read_dir(base).ok()?.flatten() {
        let name = e.file_name();
        let Some(name) = name.to_str() else { continue };
        if !(name.starts_with("log-") && name.ends_with(".txt")) {
            continue;
        }
        let Ok(m) = e.metadata() else { continue };
        if !m.is_file() {
            continue;
        }
        let t = m.modified().unwrap_or(UNIX_EPOCH);
        if best.as_ref().is_none_or(|(bt, _)| t >= *bt) {
            best = Some((t, e.path()));
        }
    }
    best.map(|(_, p)| p)
}

/// The open log (v8.6): opened once, not per line. Open + close per line ran on the game
/// thread (create_dir_all, CreateFile, the virus scanner's look at every close) for each of
/// the ~7 lines a second. Unbuffered, so a crash loses nothing; std shares read / write /
/// delete, so the uploader can copy it while the game runs.
static FILE: Mutex<Option<File>> = Mutex::new(None);

fn open() -> Option<File> {
    let path = path();
    if let Some(dir) = path.parent() {
        let _ = fs::create_dir_all(dir);
    }
    OpenOptions::new().create(true).append(true).open(&path).ok()
}

/// Epoch of the last `clock:` line (0 = none yet).
static LAST_CLOCK: AtomicU64 = AtomicU64::new(0);
/// A `clock:` line this often, so epoch values can be turned into wall-clock time anywhere in a long log.
const CLOCK_EVERY_SECS: u64 = 600;

fn now_secs() -> u64 {
    SystemTime::now().duration_since(UNIX_EPOCH).map(|d| d.as_secs()).unwrap_or(0)
}

fn write_raw(secs: u64, msg: &str) {
    // The whole line is built before the lock and goes out in ONE write: `writeln!` on an
    // unbuffered File issued a WriteFile per fragment (prefix, text, newline).
    let mut buf = String::with_capacity(msg.len() + 24);
    let _ = writeln!(buf, "[{secs}] {msg}");
    let mut g = FILE.lock().unwrap_or_else(|e| e.into_inner());
    if g.is_none() {
        *g = open();
    }
    if let Some(f) = g.as_mut()
        && f.write_all(buf.as_bytes()).is_err()
    {
        // Deleted or moved under us: open it again on the next line.
        *g = None;
    }
}

/// One line that never waits for the log lock (v8.52): at process exit (loader lock held,
/// the other threads already gone, one of them may have died holding the lock) and in the
/// unhandled-exception filter. Busy lock: the line goes through a handle of its own.
pub fn line_nowait(msg: &str) {
    let mut buf = String::with_capacity(msg.len() + 24);
    let _ = writeln!(buf, "[{}] {msg}", now_secs());
    if let Ok(mut g) = FILE.try_lock()
        && let Some(f) = g.as_mut()
    {
        let _ = f.write_all(buf.as_bytes());
        return;
    }
    if let Ok(mut f) = OpenOptions::new().append(true).open(path()) {
        let _ = f.write_all(buf.as_bytes());
    }
}

pub fn line(msg: &str) {
    if muted(msg) {
        return;
    }
    let secs = now_secs();
    // Wall-clock reference first: before every F11 mark and every 10 minutes.
    if msg.starts_with("MARK F11") || secs.saturating_sub(LAST_CLOCK.load(Ordering::Relaxed)) >= CLOCK_EVERY_SECS {
        clock_line(secs);
    }
    write_raw(secs, msg);
}

/// `EVENT <kind> <detail>`: the compact timeline for offline analysis. Never rate limited.
/// Planned kinds (other modules adopt it later): BOSS_START, BOSS_END, DEATH, WIPE, REST, LOAD, RELEASE.
/// Already used: SESSION_START.
pub fn event(kind: &str, detail: &str) {
    let secs = now_secs();
    if detail.is_empty() {
        write_raw(secs, &format!("EVENT {kind}"));
    } else {
        write_raw(secs, &format!("EVENT {kind} {detail}"));
    }
}

/// Seconds east of UTC of the local time zone now (0 if it cannot be read).
#[cfg(windows)]
pub fn local_utc_offset_secs() -> i64 {
    #[repr(C)]
    struct TimeZoneInformation {
        bias: i32,
        standard_name: [u16; 32],
        standard_date: [u16; 8],
        standard_bias: i32,
        daylight_name: [u16; 32],
        daylight_date: [u16; 8],
        daylight_bias: i32,
    }
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetTimeZoneInformation(tz: *mut TimeZoneInformation) -> u32;
    }
    // SAFETY: plain struct of integers, filled by the call.
    let mut tz: TimeZoneInformation = unsafe { std::mem::zeroed() };
    let id = unsafe { GetTimeZoneInformation(&mut tz) };
    if id == 0xFFFF_FFFF {
        return 0;
    }
    // id 2 = daylight saving in effect. Windows bias is minutes WEST of UTC.
    let extra = if id == 2 { tz.daylight_bias } else { tz.standard_bias };
    -(i64::from(tz.bias) + i64::from(extra)) * 60
}

#[cfg(not(windows))]
pub fn local_utc_offset_secs() -> i64 {
    0
}

/// `HH:MM:SS` of a unix time in a zone `offset` seconds east of UTC.
pub fn hms(epoch: u64, offset: i64) -> String {
    let day = (epoch as i64 + offset).rem_euclid(86_400);
    format!("{:02}:{:02}:{:02}", day / 3600, day / 60 % 60, day % 60)
}

/// `+hh:mm` / `-hh:mm`.
pub fn offset_label(offset: i64) -> String {
    let sign = if offset < 0 { '-' } else { '+' };
    let m = offset.abs() / 60;
    format!("{sign}{:02}:{:02}", m / 60, m % 60)
}

/// Local wall-clock time now, `HH:MM:SS`.
pub fn local_hms() -> String {
    hms(now_secs(), local_utc_offset_secs())
}

fn clock_line(secs: u64) {
    LAST_CLOCK.store(secs, Ordering::Relaxed);
    let off = local_utc_offset_secs();
    write_raw(secs, &format!("clock: epoch {secs} = local {} (UTC offset {})", hms(secs, off), offset_label(off)));
    muted_summary(secs);
}

/// How the previous run ended: read from the tail of the previous log before this run writes anything.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum PrevEnd {
    /// No earlier log to read.
    NoLog,
    /// An `EVENT SESSION_END ...` line: the process ended through our code.
    Clean,
    /// `EVENT SESSION_END crash`: the unhandled-exception filter ran.
    Crash,
    /// A session start with no SESSION_END after it: killed (Task Manager) or a crash that ran no code.
    NoExitLine,
}

/// What the tail of the log was when this run started (`session_header`, once).
static PREV_END: OnceLock<PrevEnd> = OnceLock::new();

/// How the previous run ended (`NoLog` until the session header has read the log).
pub fn previous_end() -> PrevEnd {
    *PREV_END.get().unwrap_or(&PrevEnd::NoLog)
}

/// The last 64 KB of the log as text (empty when there is no log).
fn read_tail(path: &Path) -> String {
    const TAIL_BYTES: u64 = 64 << 10;
    let Ok(mut f) = File::open(path) else {
        return String::new();
    };
    let len = f.metadata().map(|m| m.len()).unwrap_or(0);
    // A cut in the middle of a UTF-8 sequence costs one replacement character in the lossy read.
    if len > TAIL_BYTES && f.seek(SeekFrom::Start(len - TAIL_BYTES)).is_err() {
        return String::new();
    }
    let mut buf = Vec::new();
    if f.take(TAIL_BYTES).read_to_end(&mut buf).is_err() {
        return String::new();
    }
    String::from_utf8_lossy(&buf).into_owned()
}

/// Classifies the tail of the previous log: only the last session counts (an older SESSION_END
/// belongs to a run that ended days ago).
fn classify_previous(tail: &str) -> PrevEnd {
    const START: &str = "==== sekiro-coop session start ====";
    if tail.trim().is_empty() {
        return PrevEnd::NoLog;
    }
    let run = tail.rfind(START).map_or(tail, |i| &tail[i..]);
    if run.contains("EVENT SESSION_END crash") {
        PrevEnd::Crash
    } else if run.contains("EVENT SESSION_END") {
        PrevEnd::Clean
    } else {
        PrevEnd::NoExitLine
    }
}

/// First lines of a run: mod version, build id, wall clock, how the previous run ended. Called once at DLL start.
pub fn session_header() {
    let secs = now_secs();
    let built: u64 = env!("COOP_BUILD_EPOCH").parse().unwrap_or(0);
    let off = local_utc_offset_secs();
    let base = base_dir();
    let _ = fs::create_dir_all(&base);
    // A `log.txt` from an older build holds several sessions appended together: archive it
    // under its first session's start (or its mtime), never delete it.
    let legacy = base.join("log.txt");
    if legacy.is_file() {
        let stamp = first_session_epoch(&legacy)
            .map(|e| stamp_epoch(e, off))
            .or_else(|| mtime_stamp(&legacy, off))
            .unwrap_or_else(|| stamp_epoch(secs, off));
        let dst = unique_path(&base, &stamp);
        let _ = fs::rename(&legacy, &dst);
    }
    // The newest stamped file is the previous session; read how it ended before writing ours.
    let prev = classify_previous(&previous_log_file(&base).map(|p| read_tail(&p)).unwrap_or_default());
    let _ = PREV_END.set(prev);
    let _ = CURRENT.set(unique_path(&base, &stamp_epoch(secs, off)));
    write_raw(secs, "==== sekiro-coop session start ====");
    write_raw(
        secs,
        &format!(
            "version: sekiro_coop v{} build {} (built epoch {built} = local {})",
            crate::ui::MOD_VERSION,
            env!("COOP_GIT_HASH"),
            hms(built, off)
        ),
    );
    clock_line(secs);
    event("SESSION_START", &format!("build={}", env!("COOP_GIT_HASH")));
    let ended = match prev {
        PrevEnd::Clean => "clean exit",
        PrevEnd::Crash => "crashed",
        PrevEnd::NoExitLine => "no exit line (closed from Task Manager or a crash that ran no code)",
        PrevEnd::NoLog => "no earlier log",
    };
    write_raw(secs, &format!("log: previous run: {ended}"));
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn hms_formats_with_offset() {
        let midnight = 1_793_059_200 - 1_793_059_200 % 86_400;
        assert_eq!(hms(midnight + 86_399 - 20, 0), "23:59:39");
        assert_eq!(hms(midnight, 7200), "02:00:00");
        // Crosses midnight backwards.
        assert_eq!(hms(midnight + 60, -3600), "23:01:00");
        assert_eq!(hms(0, 0), "00:00:00");
    }

    #[test]
    fn offset_labels() {
        assert_eq!(offset_label(0), "+00:00");
        assert_eq!(offset_label(7200), "+02:00");
        assert_eq!(offset_label(-12_600), "-03:30");
        assert_eq!(offset_label(19_800), "+05:30");
    }

    #[test]
    fn local_offset_is_sane() {
        let o = local_utc_offset_secs();
        assert!((-14 * 3600..=14 * 3600).contains(&o));
    }

    #[test]
    fn previous_run_without_a_log() {
        assert_eq!(classify_previous(""), PrevEnd::NoLog);
        assert_eq!(classify_previous("  \r\n\t "), PrevEnd::NoLog);
    }

    #[test]
    fn previous_run_that_closed_normally() {
        let tail = "[1] ==== sekiro-coop session start ====\n[1] version: sekiro_coop v1.0.7\n[9] EVENT SESSION_END exit: the game process is exiting normally (ExitProcess)\n";
        assert_eq!(classify_previous(tail), PrevEnd::Clean);
    }

    #[test]
    fn previous_run_that_crashed() {
        let tail = "[1] ==== sekiro-coop session start ====\n[9] EVENT SESSION_END crash: access violation at 0x7ff6\n";
        assert_eq!(classify_previous(tail), PrevEnd::Crash);
    }

    #[test]
    fn previous_run_that_was_killed() {
        assert_eq!(classify_previous("[1] ==== sekiro-coop session start ====\n[9] coop: dll attached\n"), PrevEnd::NoExitLine);
    }

    #[test]
    fn only_the_last_session_counts() {
        let tail = "[1] ==== sekiro-coop session start ====\n[9] EVENT SESSION_END exit: the game process is exiting normally (ExitProcess)\n[1] ==== sekiro-coop session start ====\n[9] coop: dll attached\n";
        assert_eq!(classify_previous(tail), PrevEnd::NoExitLine);
    }

    #[test]
    fn tail_without_a_session_start() {
        assert_eq!(classify_previous("[9] EVENT SESSION_END exit: the game process is exiting normally (ExitProcess)\n"), PrevEnd::Clean);
    }

    #[test]
    fn log_file_names_carry_the_local_start_time() {
        // 2026-12-15 19:00:30 +08:00 = 1797332430.
        assert_eq!(stamp_epoch(1_797_332_430, 8 * 3600), "20261215-190030");
        // Zone and leap day edge: epoch 0 is 1970-01-01 00:00 UTC.
        assert_eq!(stamp_epoch(0, 0), "19700101-000000");
        assert_eq!(stamp_epoch(0, 8 * 3600), "19700101-080000");
        // 2024-02-29 12:00:00 UTC = 1_709_208_000.
        assert_eq!(stamp_epoch(1_709_208_000, 0), "20240229-120000");
        // Late evening in a negative zone stays on the same local day.
        assert_eq!(stamp_epoch(1_797_332_430, -5 * 3600), "20261215-060030");
    }

    #[test]
    fn a_second_log_in_the_same_second_gets_a_suffix() {
        let dir = std::env::temp_dir().join(format!("coop-log-name-test-{}", std::process::id()));
        let _ = fs::create_dir_all(&dir);
        let first = unique_path(&dir, "20261215-190030");
        assert_eq!(first.file_name().unwrap().to_string_lossy(), "log-20261215-190030.txt");
        fs::write(&first, b"").unwrap();
        let second = unique_path(&dir, "20261215-190030");
        assert_eq!(second.file_name().unwrap().to_string_lossy(), "log-20261215-190030-2.txt");
        let _ = fs::remove_dir_all(&dir);
    }

    #[test]
    fn the_first_session_epoch_is_read_from_a_legacy_log() {
        let dir = std::env::temp_dir().join(format!("coop-log-epoch-test-{}", std::process::id()));
        let _ = fs::create_dir_all(&dir);
        let p = dir.join("log.txt");
        fs::write(&p, "[1797332430] ==== sekiro-coop session start ====\n[1797332430] version: x\n").unwrap();
        assert_eq!(first_session_epoch(&p), Some(1_797_332_430));
        fs::write(&p, "no header\n").unwrap();
        assert_eq!(first_session_epoch(&p), None);
        let _ = fs::remove_dir_all(&dir);
    }
}

/// Log categories switched off (`log_off` in the settings, v8.53): the first word of a line up to
/// `:`, `[`, `(` or a space, lower case ("gpuguard", "native", "t" for the T position lines).
/// EVENT lines and the `clock:` / session header lines never pass through here.
static MUTED: Mutex<Vec<String>> = Mutex::new(Vec::new());
static ANY_MUTED: std::sync::atomic::AtomicBool = std::sync::atomic::AtomicBool::new(false);
/// Lines dropped per category since the last `clock:` line.
static DROPPED: Mutex<Vec<(String, u64)>> = Mutex::new(Vec::new());

/// The category of a line: its first word, lower case.
pub fn category(msg: &str) -> String {
    let end = msg.find([':', '[', '(', ' ']).unwrap_or(msg.len());
    msg[..end].to_ascii_lowercase()
}

/// Parses a `log_off` value ("observe, hkb, native: remote moved") into entries: a bare word is a
/// category, an entry with a `:` or a space is a line prefix (one line type of a category).
pub fn parse_categories(value: &str) -> Vec<String> {
    value.split([',', ';']).map(|s| s.trim().to_ascii_lowercase()).filter(|s| !s.is_empty()).collect()
}

/// The muted entry a line falls under, if any (see `parse_categories`).
fn muted_entry(entries: &[String], msg: &str) -> Option<String> {
    let cat = category(msg);
    entries.iter().find(|e| **e == cat || (e.contains([':', ' ']) && msg.len() >= e.len() && msg.as_bytes()[..e.len()].eq_ignore_ascii_case(e.as_bytes()))).cloned()
}

/// Sets the muted categories (settings.rs, every reload). A change is logged once.
pub fn set_muted(cats: Vec<String>) {
    let mut g = MUTED.lock().unwrap_or_else(|e| e.into_inner());
    if *g == cats {
        return;
    }
    ANY_MUTED.store(!cats.is_empty(), Ordering::Relaxed);
    *g = cats;
    let list = if g.is_empty() { "none".to_string() } else { g.join(", ") };
    drop(g);
    write_raw(now_secs(), &format!("log: categories off: {list} (settings log_off; counts in the clock lines)"));
}

fn muted(msg: &str) -> bool {
    if !ANY_MUTED.load(Ordering::Relaxed) || msg.starts_with("MARK") || msg.starts_with("CRASH") {
        return false;
    }
    let Some(cat) = muted_entry(&MUTED.lock().unwrap_or_else(|e| e.into_inner()), msg) else {
        return false;
    };
    let mut d = DROPPED.lock().unwrap_or_else(|e| e.into_inner());
    match d.iter_mut().find(|(c, _)| *c == cat) {
        Some((_, n)) => *n += 1,
        None => d.push((cat, 1)),
    }
    true
}

/// After each `clock:` line: how many lines each muted category dropped since the last one.
fn muted_summary(secs: u64) {
    let d = std::mem::take(&mut *DROPPED.lock().unwrap_or_else(|e| e.into_inner()));
    if d.is_empty() {
        return;
    }
    let parts: Vec<String> = d.iter().map(|(c, n)| format!("{c} {n}")).collect();
    write_raw(secs, &format!("log: muted lines since the last clock line: {}", parts.join(", ")));
}

#[cfg(test)]
mod category_tests {
    use super::*;

    #[test]
    fn categories_are_the_first_word() {
        assert_eq!(category("gpuguard: 0 s: 804 material uploads"), "gpuguard");
        assert_eq!(category("native[after 3 s]: Net chr"), "native");
        assert_eq!(category("T client ms=1 P=1,2,3"), "t");
        assert_eq!(category("netai send 4"), "netai");
        assert_eq!(category("ownfill (engagement): 3"), "ownfill");
        assert_eq!(parse_categories(" Observe, hkb ;t, native: remote moved"), vec!["observe", "hkb", "t", "native: remote moved"]);
        let e = parse_categories("hkb, native: remote moved");
        assert_eq!(muted_entry(&e, "native: remote moved 1.6 m off our pin").as_deref(), Some("native: remote moved"));
        assert_eq!(muted_entry(&e, "native: pin (10 s): 0 snaps"), None, "other native lines stay");
        assert_eq!(muted_entry(&e, "hkb: sent 1469 packets").as_deref(), Some("hkb"));
        assert_eq!(muted_entry(&e, "n"), None);
        assert!(parse_categories("").is_empty());
    }
}
