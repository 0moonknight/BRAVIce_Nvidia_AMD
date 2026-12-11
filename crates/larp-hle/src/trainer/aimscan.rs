//! BRAVIce: a diagnostic to find where the game keeps the ped the player aims at (step 1 of
//! the "recruit a ped" mod). Reads only: it never writes the game's memory or calls its code.
//!
//! Three pictures of the same memory (the player's ped, the objects its first words point to,
//! and the game's `.data`): `before` (taken every 2 s while not aiming), `aimed` (once the
//! right mouse button or a pad's left trigger has been held for [`SETTLE`]) and `after`
//! ([`AFTER`] once it is let go). A word that is the same before and after, and different
//! while aiming, is logged: what aiming set and letting go undid. Timers and lists that move
//! on their own do not come back, so they drop out. Aiming at a few people, and once at the
//! sky, shows the word that holds the target (an entity id or a pointer).
//! `BRAVICE_DIAG_MIRA=0` turns it off.

use std::collections::HashSet;
use std::time::{Duration, Instant};

use super::game::{ENTITY_ID, PLAYER_PED, peek, read};

/// The game's `.data` (rva, size) in build 1.0.2.1.
const DATA: (usize, usize) = (0x67e_2000, 0x43e_c398);
/// The game's `.rdata` (rva, size): where vtables are.
const RDATA: (usize, usize) = (0x5f4_1000, 0x8a_0c0c);
/// How much of the player ped is compared.
const PED_BYTES: usize = 0x4000;
/// How many of the ped's first words are followed, and how much of each object they point to.
const FOLLOW_WORDS: usize = 0x1000 / 8;
const FOLLOW_BYTES: usize = 0x800;
/// How long the button is held before the aimed picture (the aim settles on its target).
const SETTLE: Duration = Duration::from_millis(600);
/// How long after letting go the last picture is taken.
const AFTER: Duration = Duration::from_millis(700);
/// The most lines one aim logs.
const MOST: usize = 80;
/// Where an object's position is taken to be (logged as a check).
const POSITION: usize = 0x70;

/// The regions (address, length) a picture reads, chosen once per aim from the ped.
fn regions(base: usize, player: usize) -> Vec<(usize, usize)> {
    let mut out = vec![(player, PED_BYTES)];
    if let Some(ped) = read(player, FOLLOW_WORDS * 8) {
        let mut seen = HashSet::new();
        for w in ped.chunks_exact(8) {
            let w = u64::from_le_bytes(w.try_into().unwrap_or_default()) as usize;
            if w > 0x1_0000 && w % 8 == 0 && w != player && seen.insert(w) && read(w, 8).is_some() {
                out.push((w, FOLLOW_BYTES));
            }
        }
    }
    let mut at = 0;
    while at < DATA.1 {
        let n = (DATA.1 - at).min(1 << 20);
        out.push((base + DATA.0 + at, n));
        at += n;
    }
    out
}

/// The regions' bytes now (an unreadable one is empty).
fn picture(regions: &[(usize, usize)]) -> Vec<Vec<u8>> {
    regions.iter().map(|&(at, n)| read(at, n).unwrap_or_default()).collect()
}

fn position(object: usize) -> Option<[f32; 3]> {
    let b = read(object + POSITION, 12)?;
    let f = |i: usize| f32::from_le_bytes(b[i * 4..i * 4 + 4].try_into().unwrap_or_default());
    Some([f(0), f(1), f(2)])
}

/// What a word's aimed value is, when it points at one of the game's objects.
fn describe(base: usize, value: u64, here: Option<[f32; 3]>) -> String {
    let v = value as usize;
    if v < 0x1_0000 || v % 8 != 0 {
        return String::new();
    }
    let Some(vtable) = peek(v, 8).map(|t| t as usize) else {
        return String::new();
    };
    if !(vtable >= base + RDATA.0 && vtable < base + RDATA.0 + RDATA.1) {
        return String::new();
    }
    let id = peek(v + ENTITY_ID, 4).unwrap_or(0);
    let far = here.zip(position(v)).map(|(a, b)| {
        ((a[0] - b[0]).powi(2) + (a[1] - b[1]).powi(2) + (a[2] - b[2]).powi(2)).sqrt()
    });
    format!(
        " -> object vtable game+{:#x} id(+0x9c)={id:#x} distance={}",
        vtable - base,
        far.map_or("?".into(), |d| format!("{d:.1}m"))
    )
}

/// How far from the player (bytes, each way) the peds are looked for.
const SPAN: usize = 256 << 20;

/// The peds near the player in memory: objects with the player's vtable (address, entity id,
/// distance in metres), the player left out.
fn peds(player: usize) -> Vec<(usize, u32, f32)> {
    let Some(vtable) = peek(player, 8) else {
        return Vec::new();
    };
    let here = position(player);
    let mut out = Vec::new();
    let chunk = 64 << 10;
    let mut at = (player.saturating_sub(SPAN)) & !(chunk - 1);
    while at < player + SPAN {
        if let Some(b) = read(at, chunk) {
            for i in (0..chunk).step_by(16) {
                if u64::from_le_bytes(b[i..i + 8].try_into().unwrap_or_default()) == vtable && at + i != player {
                    let p = at + i;
                    let id = peek(p + ENTITY_ID, 4).unwrap_or(0) as u32;
                    let far = here
                        .zip(position(p))
                        .map_or(f32::NAN, |(a, b)| ((a[0] - b[0]).powi(2) + (a[1] - b[1]).powi(2) + (a[2] - b[2]).powi(2)).sqrt());
                    out.push((p, id, far));
                }
            }
        }
        at += chunk;
    }
    out
}

/// Which of `peds` a word's value names, by its entity id in either half.
fn names_ped(value: u64, peds: &[(usize, u32, f32)]) -> Option<String> {
    let (lo, hi) = (value as u32, (value >> 32) as u32);
    peds.iter()
        .find(|(_, id, _)| *id != 0 && (*id == lo || *id == hi))
        .map(|(p, id, far)| format!(" = ID OF PED {p:#x} (id {id:#x}, {far:.1} m)"))
}

fn compare(base: usize, player: usize, regions: &[(usize, usize)], before: &[Vec<u8>], aimed: &[Vec<u8>], after: &[Vec<u8>]) {
    let here = position(player);
    let peds = peds(player);
    let mut near: Vec<_> = peds.iter().filter(|p| p.2.is_finite()).collect();
    near.sort_by(|a, b| a.2.total_cmp(&b.2));
    tracing::info!(
        count = peds.len(),
        nearest = %near.iter().take(12).map(|(p, id, d)| format!("{id:#x}@{d:.1}m({p:#x})")).collect::<Vec<_>>().join(" "),
        "trainer diag mira: peds with the player's vtable near it in memory"
    );
    // First every word that names a ped's id (set by aiming, undone by letting go).
    let mut named = 0;
    for (r, &(at, _)) in regions.iter().enumerate() {
        let (b, m, a) = (&before[r], &aimed[r], &after[r]);
        if b.is_empty() || b.len() != m.len() || b.len() != a.len() {
            continue;
        }
        for i in (0..b.len() / 8).map(|i| i * 8) {
            let (wb, wm, wa) = (&b[i..i + 8], &m[i..i + 8], &a[i..i + 8]);
            if wb != wa || wb == wm {
                continue;
            }
            let now = u64::from_le_bytes(wm.try_into().unwrap_or_default());
            if let Some(which) = names_ped(now, &peds) {
                let word = at + i;
                let place = if word >= base + DATA.0 && word < base + DATA.0 + DATA.1 {
                    format!("game+{:#x}", word - base)
                } else {
                    format!("{at:#x}+{i:#x} (region {r})")
                };
                tracing::info!("trainer diag mira: TARGET? {place} -> {now:#x}{which}");
                named += 1;
            }
        }
    }
    tracing::info!(named, "trainer diag mira: words naming a ped's id");
    let mut lines = 0;
    for (r, &(at, _)) in regions.iter().enumerate() {
        let (b, m, a) = (&before[r], &aimed[r], &after[r]);
        if b.is_empty() || b.len() != m.len() || b.len() != a.len() {
            continue;
        }
        for i in (0..b.len() / 8).map(|i| i * 8) {
            let (wb, wm, wa) = (&b[i..i + 8], &m[i..i + 8], &a[i..i + 8]);
            if wb != wa || wb == wm {
                continue;
            }
            let word = at + i;
            if names_ped(u64::from_le_bytes(wm.try_into().unwrap_or_default()), &peds).is_some() {
                continue;
            }
            let place = if at == player {
                format!("ped+{i:#x}")
            } else if word >= base + DATA.0 && word < base + DATA.0 + DATA.1 {
                format!("game+{:#x}", word - base)
            } else {
                let from = before[0].chunks_exact(8).position(|w| {
                    u64::from_le_bytes(w.try_into().unwrap_or_default()) as usize == at
                });
                format!("[ped+{:#x}]+{i:#x}", from.unwrap_or(0) * 8)
            };
            let was = u64::from_le_bytes(wb.try_into().unwrap_or_default());
            let now = u64::from_le_bytes(wm.try_into().unwrap_or_default());
            tracing::info!(
                "trainer diag mira: {place} {was:#x} -> {now:#x} (aiming){}",
                describe(base, now, here)
            );
            lines += 1;
            if lines >= MOST {
                tracing::info!("trainer diag mira: (more left out)");
                return;
            }
        }
    }
    if lines == 0 {
        tracing::info!("trainer diag mira: nothing set by aiming and undone by letting go");
    }
}

fn right_button_down() -> bool {
    use windows_sys::Win32::UI::Input::KeyboardAndMouse::GetAsyncKeyState;
    // SAFETY: reads the button's state; no memory is passed.
    (unsafe { GetAsyncKeyState(0x02) } as u16) & 0x8000 != 0
}

fn aiming() -> bool {
    right_button_down() || crate::modules::gameinput::left_trigger_held()
}

/// Starts the diagnostic's thread (once), unless `BRAVICE_DIAG_MIRA=0`.
pub(super) fn start(base: usize) {
    if std::env::var("BRAVICE_DIAG_MIRA").is_ok_and(|v| v.trim() == "0") {
        return;
    }
    tracing::info!(
        "trainer diag mira: on (aim at a person for a second, then let go; BRAVICE_DIAG_MIRA=0 turns it off)"
    );
    let _ = std::thread::Builder::new().name("bravice diag mira".into()).spawn(move || {
        // (regions, before) while not aiming; (aimed) once settled.
        let mut before: Option<(usize, Vec<(usize, usize)>, Vec<Vec<u8>>)> = None;
        let mut taken = Instant::now() - Duration::from_secs(10);
        let mut aimed: Option<Vec<Vec<u8>>> = None;
        let mut down_since: Option<Instant> = None;
        let mut up_since: Option<Instant> = None;
        let mut aims = 0u32;
        loop {
            std::thread::sleep(Duration::from_millis(50));
            let player = peek(base + PLAYER_PED, 8).unwrap_or(0) as usize;
            if player == 0 {
                continue;
            }
            if aiming() {
                up_since = None;
                let since = *down_since.get_or_insert_with(Instant::now);
                if aimed.is_none()
                    && since.elapsed() >= SETTLE
                    && let Some((_, regions, _)) = before.as_ref()
                {
                    aimed = Some(picture(regions));
                }
                continue;
            }
            down_since = None;
            if let Some(m) = aimed.as_ref() {
                let up = *up_since.get_or_insert_with(Instant::now);
                if up.elapsed() < AFTER {
                    continue;
                }
                if let Some((who, regions, b)) = before.as_ref()
                    && *who == player
                {
                    aims += 1;
                    tracing::info!(
                        aim = aims,
                        player = format_args!("{player:#x}"),
                        player_vtable = format_args!("game+{:#x}", peek(player, 8).unwrap_or(0).wrapping_sub(base as u64)),
                        player_id = format_args!("{:#x}", peek(player + ENTITY_ID, 4).unwrap_or(0)),
                        "trainer diag mira: aim done; what it set and letting go undid:"
                    );
                    let a = picture(regions);
                    compare(base, player, regions, b, m, &a);
                }
                aimed = None;
                up_since = None;
                taken = Instant::now() - Duration::from_secs(10);
                continue;
            }
            // The picture without aiming, every 2 s (it is ~70 MB to read).
            if taken.elapsed() >= Duration::from_secs(2) {
                let regions = regions(base, player);
                let b = picture(&regions);
                before = Some((player, regions, b));
                taken = Instant::now();
            }
        }
    });
}
