//! The mod menu's cheats (`VICTORY_CHEATS=1`, off by default; test_Matport, from ReVIctory's
//! `overlay::feed`, GPL-3.0-or-later): which cheats the game's code allows ([`publish_cheats`]);
//! a choice in the F11 menu waits here ([`request_cheat`]) until one of the title's threads takes
//! it ([`take_cheat_request`]) and hands it to the game's own task queue
//! (`victory_hle::title_cheats`), and what the game did is said back ([`cheat_outcome`]).
use std::sync::Mutex;
use std::sync::OnceLock;
use std::sync::atomic::{AtomicBool, Ordering::Relaxed};
use std::time::Instant;

/// Where a cheat asked for stands.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Outcome {
    /// Asked, not taken by the game yet.
    Waiting,
    /// The game took it, and what was read back holds it.
    Applied,
    /// Refused or put back, with the reason in the text.
    Refused,
}

/// A cheat of the menu's Cheats tab (`VICTORY_CHEATS`). The HLE side
/// (`victory_hle::title_cheats`) makes it with the game's own functions, on
/// the game's update.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Cheat {
    /// The player's health back to full.
    Heal,
    /// No wanted level.
    ClearWanted,
    /// One star more.
    WantedUp,
    /// One star less.
    WantedDown,
    /// The player's vehicle repaired.
    RepairVehicle,
    /// The next weather.
    NextWeather,
    /// The clock moved on to this hour (0-23), as the game skips time.
    SetHour(u8),
    /// One of the game's own cheat vehicles spawned in front of the player:
    /// the index in [`CHEAT_VEHICLES`].
    SpawnVehicle(u8),
    /// Cash added to the player's inventory by the game's own reward path.
    AddCash,
    /// God mode turned on (`true`) or off: the player's health refilled on
    /// the game's update while on.
    GodMode(bool),
    /// Matport: no wanted level while on (the clear, on the game's update, whenever a star shows).
    NeverWanted(bool),
    /// Matport: the player's vehicle repaired every 2 s while on.
    AutoRepair(bool),
    /// Matport: the wanted level raised as far as the game takes it.
    MaxWanted,
}

/// The game's cheat vehicles the Cheats tab spawns: the number of the
/// game's dormant cheat (7-15; 12 spawns the same model as 7 and is left
/// out) and what the menu calls it. The model names are not in the game's
/// code (64-bit model hashes only, `victory_hle::title_cheats`).
pub const CHEAT_VEHICLES: [(u8, &str); 8] =
    [(7, "No. 7"), (8, "No. 8"), (9, "No. 9"), (10, "No. 10"), (11, "No. 11"), (13, "No. 13"), (14, "No. 14"), (15, "No. 15")];

impl Cheat {
    /// Each kind of cheat once (a time of day stands for all hours).
    pub const ALL: [Cheat; 13] = [
        Cheat::Heal,
        Cheat::ClearWanted,
        Cheat::WantedUp,
        Cheat::WantedDown,
        Cheat::RepairVehicle,
        Cheat::NextWeather,
        Cheat::SetHour(0),
        Cheat::SpawnVehicle(0),
        Cheat::AddCash,
        Cheat::GodMode(false),
        Cheat::NeverWanted(false),
        Cheat::AutoRepair(false),
        Cheat::MaxWanted,
    ];

    /// A number for passing through the game's task queue: the kind in the
    /// low byte, its value (an hour, a vehicle, on or off) above it.
    pub fn code(self) -> u32 {
        match self {
            Cheat::Heal => 0,
            Cheat::ClearWanted => 1,
            Cheat::WantedUp => 2,
            Cheat::WantedDown => 3,
            Cheat::RepairVehicle => 4,
            Cheat::NextWeather => 5,
            Cheat::SetHour(h) => 6 | u32::from(h % 24) << 8,
            Cheat::SpawnVehicle(i) => 7 | u32::from(i) << 8,
            Cheat::AddCash => 8,
            Cheat::GodMode(on) => 9 | u32::from(on) << 8,
            Cheat::NeverWanted(on) => 10 | u32::from(on) << 8,
            Cheat::AutoRepair(on) => 11 | u32::from(on) << 8,
            Cheat::MaxWanted => 12,
        }
    }

    pub fn from_code(code: u32) -> Option<Cheat> {
        match code & 0xff {
            6 => Some(Cheat::SetHour(((code >> 8) % 24) as u8)),
            7 => ((code >> 8) < CHEAT_VEHICLES.len() as u32).then_some(Cheat::SpawnVehicle((code >> 8) as u8)),
            9 if code >> 8 <= 1 => Some(Cheat::GodMode(code >> 8 == 1)),
            10 if code >> 8 <= 1 => Some(Cheat::NeverWanted(code >> 8 == 1)),
            11 if code >> 8 <= 1 => Some(Cheat::AutoRepair(code >> 8 == 1)),
            kind if code >> 8 == 0 => Cheat::ALL.get(kind as usize).copied().filter(|c| !c.has_value()),
            _ => None,
        }
    }

    /// The cheat without its value (what availability and outcomes are
    /// kept by).
    pub fn kind(self) -> Cheat {
        match self {
            Cheat::SetHour(_) => Cheat::SetHour(0),
            Cheat::SpawnVehicle(_) => Cheat::SpawnVehicle(0),
            Cheat::GodMode(_) => Cheat::GodMode(false),
            Cheat::NeverWanted(_) => Cheat::NeverWanted(false),
            Cheat::AutoRepair(_) => Cheat::AutoRepair(false),
            c => c,
        }
    }

    /// Whether the cheat carries a value (its code has bits above the kind).
    fn has_value(self) -> bool {
        matches!(self, Cheat::SetHour(_) | Cheat::SpawnVehicle(_) | Cheat::GodMode(_) | Cheat::NeverWanted(_) | Cheat::AutoRepair(_))
    }

    /// What the menu calls it.
    pub fn label(self) -> &'static str {
        match self {
            Cheat::Heal => "Heal",
            Cheat::ClearWanted => "Clear wanted level",
            Cheat::WantedUp => "Wanted level +1",
            Cheat::WantedDown => "Wanted level −1",
            Cheat::RepairVehicle => "Repair vehicle",
            Cheat::NextWeather => "Next weather",
            Cheat::SetHour(_) => "Time of day",
            Cheat::SpawnVehicle(_) => "Spawn a cheat vehicle",
            Cheat::AddCash => "Add cash",
            Cheat::GodMode(_) => "God mode",
            Cheat::NeverWanted(_) => "Never wanted",
            Cheat::AutoRepair(_) => "Auto-repair vehicle",
            Cheat::MaxWanted => "Max wanted level",
        }
    }
}

/// What the HLE side said of each cheat (whether the game's functions are
/// the ones expected), and what came of the ones asked for.
#[derive(Clone, Debug, Default)]
pub struct Cheats {
    /// `None`: not checked yet.
    pub each: Option<Vec<(Cheat, Result<(), String>)>>,
    /// The last outcome of each cheat asked for, and when.
    pub done: Vec<(Cheat, Outcome, String, Instant)>,
}

static CHEATS: Mutex<Cheats> = Mutex::new(Cheats { each: None, done: Vec::new() });
/// The cheats asked for and not taken yet, oldest first, with when.
static CHEAT_QUEUE: Mutex<std::collections::VecDeque<(Cheat, Instant)>> = Mutex::new(std::collections::VecDeque::new());
static CHEAT_PENDING: AtomicBool = AtomicBool::new(false);
/// A function of the HLE side's that may take waiting cheats on the title's
/// thread ([`title_thread_point`]).
static CHEAT_THREAD_POINT: std::sync::OnceLock<fn()> = std::sync::OnceLock::new();
/// Whether the HLE side wants [`title_thread_point`] even with no cheat
/// waiting (god mode refills the health on the game's update while on).
static CHEAT_TICKING: AtomicBool = AtomicBool::new(false);
/// Whether god mode is on, as the HLE side last made it (what the menu's
/// button shows).
static GOD_MODE: AtomicBool = AtomicBool::new(false);
/// At most this many cheats wait (more clicks while the game is busy are
/// refused, not stacked).
const CHEAT_QUEUE_MAX: usize = 4;

/// Sets what [`title_thread_point`] runs while a cheat waits.
pub fn set_cheat_thread_point(f: fn()) {
    let _ = CHEAT_THREAD_POINT.set(f);
}

/// Whether [`title_thread_point`] calls the HLE side's function on every
/// call of the title's, not only while a cheat waits.
pub fn set_cheat_ticking(on: bool) {
    CHEAT_TICKING.store(on, Relaxed);
}

/// God mode is on or off now (the HLE side made it so).
pub fn set_god_mode(on: bool) {
    GOD_MODE.store(on, Relaxed);
}

/// Whether god mode is on.
pub fn god_mode() -> bool {
    GOD_MODE.load(Relaxed)
}

/// Matport: whether never-wanted and the vehicle's auto-repair are on (the HLE side sets them).
static NEVER_WANTED: AtomicBool = AtomicBool::new(false);
static AUTO_REPAIR: AtomicBool = AtomicBool::new(false);

pub fn set_never_wanted(on: bool) {
    NEVER_WANTED.store(on, Relaxed);
}

pub fn never_wanted() -> bool {
    NEVER_WANTED.load(Relaxed)
}

pub fn set_auto_repair(on: bool) {
    AUTO_REPAIR.store(on, Relaxed);
}

pub fn auto_repair() -> bool {
    AUTO_REPAIR.load(Relaxed)
}

/// Whether the Cheats tab is on (`VICTORY_CHEATS`, else the menu's saved
/// choice; off by default).
pub fn cheats_enabled() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_CHEATS").is_some_and(|v| v == "1"))
}

/// Whether each cheat can be made (`Err`: why not, shown in the menu).
pub fn publish_cheats(each: Vec<(Cheat, Result<(), String>)>) {
    CHEATS.lock().unwrap_or_else(|e| e.into_inner()).each = Some(each);
}

pub fn cheats() -> Cheats {
    CHEATS.lock().unwrap_or_else(|e| e.into_inner()).clone()
}

/// What the menu was told of `cheat` last.
pub fn last_cheat_outcome(cheat: Cheat) -> Option<(Outcome, String)> {
    cheats().done.iter().find(|d| d.0.kind() == cheat.kind()).map(|d| (d.1, d.2.clone()))
}

/// What came of a cheat asked for, for the menu (and the log, by the
/// caller).
pub fn cheat_outcome(cheat: Cheat, outcome: Outcome, text: String) {
    let mut cheats = CHEATS.lock().unwrap_or_else(|e| e.into_inner());
    cheats.done.retain(|d| d.0.kind() != cheat.kind());
    cheats.done.push((cheat, outcome, text, Instant::now()));
}

/// The menu asks for `cheat` (a click). Refused when the tab is off, when
/// the HLE side said it cannot be made, or when too many wait.
pub fn request_cheat(cheat: Cheat) {
    let refused = |why: &str| cheat_outcome(cheat, Outcome::Refused, why.to_owned());
    if !cheats_enabled() {
        return refused("Cheats desligados: ative no lançador (aba Configurações).");
    }
    match cheats().each.as_ref().and_then(|each| each.iter().find(|e| e.0 == cheat.kind()).map(|e| e.1.clone())) {
        Some(Ok(())) => {}
        Some(Err(why)) => return refused(&why),
        None => return refused("Not checked yet: the game's code is compared once it is loaded."),
    }
    let mut queue = CHEAT_QUEUE.lock().unwrap_or_else(|e| e.into_inner());
    // A second click on the same kind replaces the value (another hour).
    if let Some(waiting) = queue.iter_mut().find(|q| q.0.kind() == cheat.kind()) {
        waiting.0 = cheat;
        return;
    }
    if queue.len() >= CHEAT_QUEUE_MAX {
        drop(queue);
        return refused("The game has not taken the last ones yet; try again in a moment.");
    }
    queue.push_back((cheat, Instant::now()));
    CHEAT_PENDING.store(true, Relaxed);
    drop(queue);
    tracing::info!(cheat = cheat.label(), "menu: cheat asked for (made by the game's own functions on its update)");
    cheat_outcome(cheat, Outcome::Waiting, "Asked; waiting for one of the game's threads.".to_owned());
}

/// Whether a cheat waits (one load: the title's threads ask often).
#[inline]
pub fn cheats_pending() -> bool {
    CHEAT_PENDING.load(Relaxed)
}

/// Whether the HLE side wants a call on one of the title's threads: a
/// cheat waits, or god mode is on (two atomic loads: the title's
/// task-queue hook asks on every call).
#[inline]
pub fn cheat_wants_thread() -> bool {
    CHEAT_PENDING.load(Relaxed) || CHEAT_TICKING.load(Relaxed)
}

/// How long the oldest waiting cheat has waited.
pub fn cheat_request_age() -> Option<std::time::Duration> {
    CHEAT_QUEUE.lock().unwrap_or_else(|e| e.into_inner()).front().map(|q| q.1.elapsed())
}

/// The oldest cheat asked for, once.
pub fn take_cheat_request() -> Option<Cheat> {
    let mut queue = CHEAT_QUEUE.lock().unwrap_or_else(|e| e.into_inner());
    let taken = queue.pop_front().map(|q| q.0);
    if queue.is_empty() {
        CHEAT_PENDING.store(false, Relaxed);
    }
    taken
}

/// The cheats that wait, each said refused with `why` (the tab was turned
/// off before the game took them).
pub fn drop_cheat_requests(why: &str) {
    while let Some(cheat) = take_cheat_request() {
        cheat_outcome(cheat, Outcome::Refused, why.to_owned());
    }
}


/// The title called into our layer: the HLE side's function, while a cheat waits or god mode
/// ticks ([`set_cheat_thread_point`]).
pub fn title_thread_point() {
    if cheat_wants_thread()
        && let Some(f) = CHEAT_THREAD_POINT.get()
    {
        f();
    }
}
