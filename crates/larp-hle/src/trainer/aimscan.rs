//! BRAVIce: a diagnostic to confirm where the game keeps the entity the player aims at (step 1
//! of the "recruit a ped" mod). Reads only: it never writes the game's memory or calls its code.
//!
//! What the earlier runs showed (build 1.0.2.1): the player's ped global ([`PLAYER_PED`]) points
//! at a 0x100-byte entity record in a table of them (slot = id's low byte, id at `+0x9c`,
//! position at `+0x70`). Aiming wrote the aimed entity's record, or its id, at three places
//! of the game's `.data` ([`WINDOWS`]). This version watches only those windows (cheap: no
//! stutter) and logs, every time what they name changes, the entities named there and
//! whether the player is aiming, with each one's distance. Off unless `BRAVICE_DIAG_MIRA=1`.

use std::time::Duration;

use super::game::{ENTITY_ID, PLAYER_PED, peek, read};

/// The windows (rva, length) watched: an array where an entity record replaces the player's
/// while aiming, an (aimed id, player id) pair, and one more word the aim wrote.
const WINDOWS: [(&str, usize, usize); 3] =
    [("targets", 0x760_e800, 0x400), ("pair", 0xa95_2b00, 0x300), ("aim", 0xa9c_c000, 0x200)];
/// An entity record's size, and the slots of its table (the id's low byte).
const RECORD: usize = 0x100;
const SLOTS: usize = 0x100;
const POSITION: usize = 0x70;

fn vec3(object: usize, at: usize) -> Option<[f32; 3]> {
    let b = read(object + at, 12)?;
    let f = |i: usize| f32::from_le_bytes(b[i * 4..i * 4 + 4].try_into().unwrap_or_default());
    let v = [f(0), f(1), f(2)];
    v.iter().all(|c| c.is_finite()).then_some(v)
}

fn distance(a: usize, b: usize) -> Option<f32> {
    let (p, q) = (vec3(a, POSITION)?, vec3(b, POSITION)?);
    Some(((p[0] - q[0]).powi(2) + (p[1] - q[1]).powi(2) + (p[2] - q[2]).powi(2)).sqrt())
}

/// The record an entity id names in the player's table, if that record has that id.
fn record_of(table: usize, id: u32) -> Option<usize> {
    if id == 0 || id == u32::MAX {
        return None;
    }
    let at = table + (id as usize & (SLOTS - 1)) * RECORD;
    (peek(at + ENTITY_ID, 4)? as u32 == id).then_some(at)
}

/// What a window names now: (offset, "record"/"id", the record), in order.
fn named(base: usize, table: usize, vtable: u64, rva: usize, n: usize) -> Vec<(usize, &'static str, usize)> {
    let Some(b) = read(base + rva, n) else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for i in (0..n).step_by(8) {
        let w = u64::from_le_bytes(b[i..i + 8].try_into().unwrap_or_default());
        let p = w as usize;
        if p >= table && p < table + SLOTS * RECORD && p % RECORD == 0 && peek(p, 8) == Some(vtable) {
            out.push((i, "record", p));
            continue;
        }
        for (half, id) in [(0, w as u32), (4, (w >> 32) as u32)] {
            if let Some(r) = record_of(table, id) {
                out.push((i + half, "id", r));
            }
        }
    }
    out
}

fn right_button_down() -> bool {
    use windows_sys::Win32::UI::Input::KeyboardAndMouse::GetAsyncKeyState;
    // SAFETY: reads the button's state; no memory is passed.
    (unsafe { GetAsyncKeyState(0x02) } as u16) & 0x8000 != 0
}

fn aiming() -> bool {
    right_button_down() || crate::modules::gameinput::left_trigger_held()
}

/// Starts the diagnostic's thread (once), only when `BRAVICE_DIAG_MIRA=1` asks for it.
pub(super) fn start(base: usize) {
    if !std::env::var("BRAVICE_DIAG_MIRA").is_ok_and(|v| v.trim() == "1") {
        return;
    }
    tracing::info!("trainer diag mira v5: on (watches where the aim target is kept; BRAVICE_DIAG_MIRA=1 turned it on)");
    let _ = std::thread::Builder::new().name("bravice diag mira".into()).spawn(move || {
        let mut last: Vec<Vec<(usize, &'static str, usize)>> = vec![Vec::new(); WINDOWS.len()];
        let mut was_aiming = false;
        loop {
            std::thread::sleep(Duration::from_millis(100));
            let player = peek(base + PLAYER_PED, 8).unwrap_or(0) as usize;
            let Some(vtable) = (player != 0).then(|| peek(player, 8)).flatten() else {
                continue;
            };
            let table = player & !(SLOTS * RECORD - 1);
            let aim = aiming();
            if aim != was_aiming {
                tracing::info!(aiming = aim, "trainer diag mira v5: aim {}", if aim { "pressed" } else { "let go" });
                was_aiming = aim;
            }
            for (w, &(name, rva, n)) in WINDOWS.iter().enumerate() {
                let now = named(base, table, vtable, rva, n);
                if now == last[w] {
                    continue;
                }
                let shown: Vec<String> = now
                    .iter()
                    .filter(|(_, _, r)| *r != player)
                    .map(|(off, how, r)| {
                        format!(
                            "+{:#x}:{how}:{:#x}@{}",
                            rva + off,
                            peek(r + ENTITY_ID, 4).unwrap_or(0),
                            distance(player, *r).map_or("?".into(), |d| format!("{d:.1}m"))
                        )
                    })
                    .collect();
                tracing::info!(
                    window = name,
                    aiming = aim,
                    player_entries = now.iter().filter(|(_, _, r)| *r == player).count(),
                    others = %shown.join(" "),
                    "trainer diag mira v5: what the window names changed"
                );
                last[w] = now;
            }
        }
    });
}
