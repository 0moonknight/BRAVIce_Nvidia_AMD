//! BRAVIce: the F11 trainer, a mod menu for story mode. A window of its own over the game
//! (`ui`, moved with the mouse by its title), and the game's own functions to do what it offers
//! (`game`, ported from BRAVIce's cheats tab): immortality, health, wanted level, cash, the
//! player's vehicle repaired, vehicles made in front of the player from every vehicle model the
//! game has registered (searchable), the weather and the time of day.

mod aimscan;
mod companion;
mod garage;
mod scenarios;
mod game;
mod paint;
mod ui;

pub use companion::input as companion_input;
pub use ui::{is_open, poll, wheel};

/// Hooks the game for the trainer (build 1.0.2.1; another build is left alone and said so).
///
/// # Safety
/// `base` is the mapped title image, its TLS loads already redirected, before title code runs.
pub unsafe fn install(base: usize) {
    // SAFETY: by the caller.
    unsafe { game::install(base) }
}
