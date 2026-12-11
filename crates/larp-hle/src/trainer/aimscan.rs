//! BRAVIce: a diagnostic to find where the game keeps the ped the player aims at (step 1 of
//! the "recruit a ped" mod). Reads only: it never writes the game's memory or calls its code.
//!
//! While the right mouse button (or a pad's left trigger) is up it keeps a picture of the player's ped (and the objects
//! its first words point to) and of the game's `.data`; when the button has been held for
//! [`SETTLE`], it takes the picture again and logs every word that changed to point at another
//! ped (an object with the player ped's vtable, or one of the image's vtables), with that
//! object's entity id and the distance to it. Aiming at a few people in turn shows the word
//! that follows the aim. `BRAVICE_DIAG_MIRA=0` turns it off.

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
const SETTLE: Duration = Duration::from_millis(500);
/// The most lines one aim logs.
const MOST: usize = 60;
/// Where a ped's position is taken to be (the matrix's last row, after the forward vector
/// at +0x50; logged as a check: the distances should look right).
const POSITION: usize = 0x70;

/// One picture: the regions (address, bytes) compared.
struct Picture {
    regions: Vec<(usize, Vec<u8>)>,
}

fn picture(base: usize, player: usize) -> Picture {
    let mut regions = Vec::new();
    if let Some(ped) = read(player, PED_BYTES) {
        let words: Vec<usize> = ped[..FOLLOW_WORDS * 8]
            .chunks_exact(8)
            .map(|w| u64::from_le_bytes(w.try_into().unwrap_or_default()) as usize)
            .collect();
        regions.push((player, ped));
        let mut seen = HashSet::new();
        for w in words {
            if w > 0x1_0000 && w % 8 == 0 && w != player && seen.insert(w)
                && let Some(obj) = read(w, FOLLOW_BYTES)
            {
                regions.push((w, obj));
            }
        }
    }
    // The .data in pieces: a piece that cannot be read is left out.
    let mut at = 0;
    while at < DATA.1 {
        let n = (DATA.1 - at).min(1 << 20);
        if let Some(b) = read(base + DATA.0 + at, n) {
            regions.push((base + DATA.0 + at, b));
        }
        at += n;
    }
    Picture { regions }
}

fn position(object: usize) -> Option<[f32; 3]> {
    let b = read(object + POSITION, 12)?;
    let f = |i: usize| f32::from_le_bytes(b[i * 4..i * 4 + 4].try_into().unwrap_or_default());
    Some([f(0), f(1), f(2)])
}

fn distance(a: [f32; 3], b: [f32; 3]) -> f32 {
    ((a[0] - b[0]).powi(2) + (a[1] - b[1]).powi(2) + (a[2] - b[2]).powi(2)).sqrt()
}

/// What `value` points at, when it looks like a ped: (same vtable as the player's, entity id).
fn ped_like(base: usize, value: usize, player: usize, player_vtable: usize) -> Option<(bool, u32)> {
    if value < 0x1_0000 || value % 8 != 0 || value == player {
        return None;
    }
    let vtable = peek(value, 8)? as usize;
    let same = vtable == player_vtable;
    let in_rdata = vtable >= base + RDATA.0 && vtable < base + RDATA.0 + RDATA.1;
    if !same && !in_rdata {
        return None;
    }
    let id = peek(value + ENTITY_ID, 4)? as u32;
    (id != 0 || same).then_some((same, id))
}

fn compare(base: usize, player: usize, before: &Picture, after: &Picture) {
    let player_vtable = peek(player, 8).unwrap_or(0) as usize;
    let here = position(player);
    let mut lines = 0;
    for ((at, old), (at2, new)) in before.regions.iter().zip(&after.regions) {
        if at != at2 || old.len() != new.len() {
            continue;
        }
        for (i, (o, n)) in old.chunks_exact(8).zip(new.chunks_exact(8)).enumerate() {
            if o == n {
                continue;
            }
            let value = u64::from_le_bytes(n.try_into().unwrap_or_default()) as usize;
            let Some((same, id)) = ped_like(base, value, player, player_vtable) else {
                continue;
            };
            let word = at + i * 8;
            let place = if *at == player {
                format!("ped+{:#x}", i * 8)
            } else if word >= base + DATA.0 && word < base + DATA.0 + DATA.1 {
                format!("game+{:#x}", word - base)
            } else {
                let from = before.regions[0].1.chunks_exact(8).position(|w| {
                    u64::from_le_bytes(w.try_into().unwrap_or_default()) as usize == *at
                });
                format!("[ped+{:#x}]+{:#x}", from.unwrap_or(0) * 8, i * 8)
            };
            let far = here.zip(position(value)).map(|(a, b)| distance(a, b));
            tracing::info!(
                place,
                target = format_args!("{value:#x}"),
                same_vtable = same,
                vtable = format_args!("{:#x}", peek(value, 8).unwrap_or(0).wrapping_sub(base as u64)),
                entity_id = id,
                distance_m = far.map(|d| format!("{d:.1}")),
                "trainer diag mira: a word changed to point at a ped while aiming"
            );
            lines += 1;
            if lines >= MOST {
                tracing::info!("trainer diag mira: (more left out)");
                return;
            }
        }
    }
    if lines == 0 {
        tracing::info!("trainer diag mira: aimed, and nothing changed to point at a ped");
    }
}

fn right_button_down() -> bool {
    use windows_sys::Win32::UI::Input::KeyboardAndMouse::GetAsyncKeyState;
    // SAFETY: reads the button's state; no memory is passed.
    (unsafe { GetAsyncKeyState(0x02) } as u16) & 0x8000 != 0
}

/// Starts the diagnostic's thread (once), unless `BRAVICE_DIAG_MIRA=0`.
pub(super) fn start(base: usize) {
    if std::env::var("BRAVICE_DIAG_MIRA").is_ok_and(|v| v.trim() == "0") {
        return;
    }
    tracing::info!(
        "trainer diag mira: on (hold the right mouse button on a person for a second; BRAVICE_DIAG_MIRA=0 turns it off)"
    );
    let _ = std::thread::Builder::new().name("bravice diag mira".into()).spawn(move || {
        let mut before: Option<Picture> = None;
        let mut taken = Instant::now() - Duration::from_secs(10);
        let mut down_since: Option<Instant> = None;
        let mut done = false;
        let mut aims = 0u32;
        loop {
            std::thread::sleep(Duration::from_millis(50));
            let player = peek(base + PLAYER_PED, 8).unwrap_or(0) as usize;
            if player == 0 {
                continue;
            }
            if right_button_down() || crate::modules::gameinput::left_trigger_held() {
                let since = *down_since.get_or_insert_with(Instant::now);
                if !done && since.elapsed() >= SETTLE
                    && let Some(before) = before.as_ref()
                {
                    aims += 1;
                    tracing::info!(aim = aims, "trainer diag mira: aimed picture");
                    let after = picture(base, player);
                    compare(base, player, before, &after);
                    done = true;
                }
            } else {
                down_since = None;
                done = false;
                // The picture without aiming, every 2 s (it is ~70 MB to read).
                if taken.elapsed() >= Duration::from_secs(2) {
                    before = Some(picture(base, player));
                    taken = Instant::now();
                }
            }
        }
    });
}
