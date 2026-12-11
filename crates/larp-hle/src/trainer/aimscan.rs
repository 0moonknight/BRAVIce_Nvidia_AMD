//! BRAVIce: a diagnostic to find where the game keeps the entity the player aims at (step 1 of
//! the "recruit a ped" mod). Reads only: it never writes the game's memory or calls its code.
//!
//! What the earlier runs showed: the player's ped global ([`PLAYER_PED`]) points at a 0x100-byte
//! entity record in a table of them (about 200 entities near the player: people, animals,
//! vehicles, props), each with its id at `+0x9c`, its forward vector at `+0x50` and its
//! position at `+0x70`. Aiming turns the player to the target, so the entity whose direction
//! is closest to the player's forward is taken as the one aimed at ([`pick`]).
//!
//! Three pictures of the same memory (the player's record, the objects it points to, two deep,
//! and the game's `.data`): `before` (every 2 s while not aiming), `aimed` (once the right
//! mouse button or a pad's left trigger has been held for [`SETTLE`]) and `after` ([`AFTER`]
//! once it is let go). A word the same before and after and different while aiming is what
//! aiming set; one of those that holds the picked entity's id or address is logged as a MATCH.
//! `BRAVICE_DIAG_MIRA=0` turns it off.

use std::collections::HashSet;
use std::time::{Duration, Instant};

use super::game::{ENTITY_ID, PLAYER_PED, peek, read};

/// The game's `.data` (rva, size) in build 1.0.2.1.
const DATA: (usize, usize) = (0x67e_2000, 0x43e_c398);
/// The game's `.rdata` (rva, size): where vtables are.
const RDATA: (usize, usize) = (0x5f4_1000, 0x8a_0c0c);
/// An entity record's size.
const RECORD: usize = 0x100;
/// How much of each object the player's record points to is compared, and of the objects
/// those point to (from their first [`DEEP_WORDS`] words).
const FOLLOW_BYTES: usize = 0x1000;
const DEEP_WORDS: usize = 0x200 / 8;
const DEEP_BYTES: usize = 0x400;
/// How long the button is held before the aimed picture (the aim settles on its target).
const SETTLE: Duration = Duration::from_millis(600);
/// How long after letting go the last picture is taken.
const AFTER: Duration = Duration::from_millis(700);
/// The most other lines one aim logs.
const MOST: usize = 60;
/// A record's forward vector and position.
const FORWARD: usize = 0x50;
const POSITION: usize = 0x70;
/// How far from the player (bytes, each way) entity records are looked for.
const SPAN: usize = 256 << 20;
/// How far (metres) an aimed entity can be.
const REACH: f32 = 40.0;

fn vec3(object: usize, at: usize) -> Option<[f32; 3]> {
    let b = read(object + at, 12)?;
    let f = |i: usize| f32::from_le_bytes(b[i * 4..i * 4 + 4].try_into().unwrap_or_default());
    let v = [f(0), f(1), f(2)];
    v.iter().all(|c| c.is_finite()).then_some(v)
}

fn sub(a: [f32; 3], b: [f32; 3]) -> [f32; 3] {
    [a[0] - b[0], a[1] - b[1], a[2] - b[2]]
}

fn len(a: [f32; 3]) -> f32 {
    (a[0] * a[0] + a[1] * a[1] + a[2] * a[2]).sqrt()
}

fn words(b: &[u8]) -> impl Iterator<Item = usize> + '_ {
    b.chunks_exact(8).map(|w| u64::from_le_bytes(w.try_into().unwrap_or_default()) as usize)
}

fn pointer(w: usize) -> bool {
    w > 0x1_0000 && w % 8 == 0 && w < 0x7fff_ffff_ffff
}

/// The regions (address, length) a picture reads, chosen once from the player's record.
fn regions(base: usize, player: usize) -> Vec<(usize, usize)> {
    let mut out = vec![(player, RECORD)];
    let mut seen = HashSet::from([player]);
    if let Some(record) = read(player, RECORD) {
        for w in words(&record) {
            if pointer(w) && seen.insert(w) && read(w, 8).is_some() {
                out.push((w, FOLLOW_BYTES));
                if let Some(obj) = read(w, DEEP_WORDS * 8) {
                    for d in words(&obj) {
                        if pointer(d) && seen.insert(d) && read(d, 8).is_some() {
                            out.push((d, DEEP_BYTES));
                        }
                    }
                }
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

/// An entity record near the player's: address, id, distance (m), angle off the player's
/// forward (degrees).
#[derive(Clone, Copy)]
struct Entity {
    at: usize,
    id: u32,
    distance: f32,
    angle: f32,
}

/// The entity records near the player in memory (with the player's vtable), the player left out.
fn entities(player: usize) -> Vec<Entity> {
    let (Some(vtable), Some(here), Some(forward)) = (peek(player, 8), vec3(player, POSITION), vec3(player, FORWARD)) else {
        return Vec::new();
    };
    let mut out = Vec::new();
    let chunk = 64 << 10;
    let mut at = (player.saturating_sub(SPAN)) & !(chunk - 1);
    while at < player + SPAN {
        if let Some(b) = read(at, chunk) {
            for i in (0..chunk).step_by(16) {
                if u64::from_le_bytes(b[i..i + 8].try_into().unwrap_or_default()) != vtable || at + i == player {
                    continue;
                }
                let p = at + i;
                let Some(there) = vec3(p, POSITION) else { continue };
                let to = sub(there, here);
                let distance = len(to);
                let cos = (to[0] * forward[0] + to[1] * forward[1] + to[2] * forward[2]) / (distance * len(forward)).max(1e-6);
                out.push(Entity {
                    at: p,
                    id: peek(p + ENTITY_ID, 4).unwrap_or(0) as u32,
                    distance,
                    angle: cos.clamp(-1.0, 1.0).acos().to_degrees(),
                });
            }
        }
        at += chunk;
    }
    out
}

/// The entities most in line with the player's forward within [`REACH`], best first.
fn pick(player: usize) -> Vec<Entity> {
    let mut all: Vec<Entity> = entities(player)
        .into_iter()
        .filter(|e| e.distance > 0.3 && e.distance < REACH && e.angle < 25.0)
        .collect();
    // The angle counts most; a nearer one wins a close call.
    all.sort_by(|a, b| (a.angle + a.distance * 0.2).total_cmp(&(b.angle + b.distance * 0.2)));
    all.truncate(4);
    all
}

fn hex(b: &[u8]) -> String {
    b.chunks(8)
        .map(|w| w.iter().rev().map(|x| format!("{x:02x}")).collect::<String>())
        .collect::<Vec<_>>()
        .join(" ")
}

/// Whether `value` names `e`: its id in either half, or its record's address (or within it).
fn names(value: u64, e: &Entity) -> bool {
    let (lo, hi) = (value as u32, (value >> 32) as u32);
    (e.id != 0 && (lo == e.id || hi == e.id)) || (value as usize >= e.at && (value as usize) < e.at + RECORD)
}

#[allow(clippy::too_many_arguments)]
fn compare(base: usize, regions: &[(usize, usize)], before: &[Vec<u8>], aimed: &[Vec<u8>], after: &[Vec<u8>], picked: &[Entity]) {
    for (n, e) in picked.iter().enumerate() {
        tracing::info!(
            rank = n + 1,
            record = format_args!("{:#x}", e.at),
            id = format_args!("{:#x}", e.id),
            distance_m = format_args!("{:.1}", e.distance),
            angle_deg = format_args!("{:.1}", e.angle),
            bytes = %read(e.at, RECORD).map(|b| hex(&b)).unwrap_or_default(),
            "trainer diag mira: in line with the aim"
        );
    }
    if picked.is_empty() {
        tracing::info!("trainer diag mira: no entity in line with the aim within 40 m");
    }
    let place = |r: usize, at: usize, i: usize| {
        let word = at + i;
        if word >= base + DATA.0 && word < base + DATA.0 + DATA.1 {
            format!("game+{:#x}", word - base)
        } else if r == 0 {
            format!("player+{i:#x}")
        } else {
            let via = words(&before[0]).position(|w| w == at).map(|k| format!("[player+{:#x}]", k * 8));
            format!("{}+{i:#x} (region {r})", via.unwrap_or_else(|| format!("{at:#x}")))
        }
    };
    let mut matches = 0;
    let mut others = 0;
    for (r, &(at, _)) in regions.iter().enumerate() {
        let (b, m, a) = (&before[r], &aimed[r], &after[r]);
        if b.is_empty() || b.len() != m.len() || b.len() != a.len() {
            continue;
        }
        let in_data = at >= base + DATA.0 && at < base + DATA.0 + DATA.1;
        for i in (0..b.len() / 8).map(|i| i * 8) {
            let (wb, wm, wa) = (&b[i..i + 8], &m[i..i + 8], &a[i..i + 8]);
            if wb != wa || wb == wm {
                continue;
            }
            let was = u64::from_le_bytes(wb.try_into().unwrap_or_default());
            let now = u64::from_le_bytes(wm.try_into().unwrap_or_default());
            if let Some(rank) = picked.iter().position(|e| names(now, e)) {
                tracing::info!(
                    "trainer diag mira: MATCH rank {} {} {was:#x} -> {now:#x}",
                    rank + 1,
                    place(r, at, i)
                );
                matches += 1;
            } else if !in_data && others < MOST {
                let what = if pointer(now as usize)
                    && let Some(v) = peek(now as usize, 8)
                    && (v as usize) >= base + RDATA.0
                    && (v as usize) < base + RDATA.0 + RDATA.1
                {
                    format!(" -> object vtable game+{:#x}", v as usize - base)
                } else {
                    String::new()
                };
                tracing::info!("trainer diag mira: {} {was:#x} -> {now:#x}{what}", place(r, at, i));
                others += 1;
            }
        }
    }
    tracing::info!(matches, "trainer diag mira: words naming the entity in line with the aim");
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
        let mut before: Option<(usize, Vec<(usize, usize)>, Vec<Vec<u8>>)> = None;
        let mut taken = Instant::now() - Duration::from_secs(10);
        let mut aimed: Option<(Vec<Vec<u8>>, Vec<Entity>)> = None;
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
                    let m = picture(regions);
                    aimed = Some((m, pick(player)));
                }
                continue;
            }
            down_since = None;
            if let Some((m, picked)) = aimed.as_ref() {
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
                        player_id = format_args!("{:#x}", peek(player + ENTITY_ID, 4).unwrap_or(0)),
                        player_bytes = %read(player, RECORD).map(|b| hex(&b)).unwrap_or_default(),
                        "trainer diag mira: aim done"
                    );
                    let a = picture(regions);
                    compare(base, regions, b, m, &a, picked);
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
