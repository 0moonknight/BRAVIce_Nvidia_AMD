//! The F11 trainer's work in the game: story-mode cheats made by the game's own functions, on
//! the game's own update, only when the user clicks. Ported from BRAVIce
//! (`bravice-hle/src/title_cheats.rs`, where every function below was found and tried; build
//! 1.0.2.1 of game_scarlett_master.exe), on larp's hooks (`larp_loader::callhook`).
//!
//! How a click reaches the game: the game's task-queue function (+0x2e5b80) is hooked at its
//! entry. The threads that call it have the game's task queues; when something waits, the hook
//! hands a closure to queue 4 (as the game's own cheat entry does), and the game's update runs it
//! a moment later ([`run`]). That is the only path the cheats take: in BRAVIce's logs it is the
//! one that worked (the settings update is not entered in the world).
//!
//! Every function and the instructions that name its globals are compared at load
//! ([`CHECKS`], as the loader left them: its TLS pass turns `mov r64, gs:[0x58]` into calls);
//! a cheat whose code differs (another build) is refused and the window says why.
//!
//! The vehicle list is read from the game's model registry, with reads only (no call of the
//! game's): each registered model whose info says vehicle (`[info+0x99] & 7 == 5`, as
//! `crate::vehicle` reads it), with its type (`[info+0x1dc]`).

use std::collections::VecDeque;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU64, AtomicUsize, Ordering::Relaxed};
use std::sync::{Mutex, OnceLock};
use std::time::Duration;

/// What the window asks of the game.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Action {
    Heal,
    God(bool),
    NeverWanted(bool),
    /// The wanted level asked for, 0 to 5.
    Wanted(u8),
    /// The wanted level kept at the one asked for (`Some`), or let go.
    HoldWanted(Option<u8>),
    /// Dollars to add.
    Cash(i64),
    Repair,
    AutoRepair(bool),
    /// The game's own weather step (kept for its checks; the trainer sets a weather by name now:
    /// `companion::set_weather`).
    #[allow(dead_code)]
    NextWeather,
    Hour(u8),
    /// A vehicle model by its 64-bit hash, in front of the player.
    Spawn(u64),
}

impl Action {
    /// The checks it needs besides [`ALWAYS`].
    fn needs(self) -> &'static [&'static str] {
        match self {
            Action::Heal | Action::God(_) => &[
                "heal cheat",
                "heal guard",
                "health refill",
                "health component",
                "health values",
            ],
            Action::NeverWanted(_) | Action::Wanted(_) | Action::HoldWanted(_) => &[
                "set wanted level",
                "wanted component",
                "raise wanted level",
                "lower wanted level",
            ],
            Action::Repair | Action::AutoRepair(_) => &[
                "vehicle repair cheat",
                "vehicle repair",
                "vehicle parts",
                "part repair",
            ],
            Action::NextWeather => &["next weather"],
            Action::Hour(_) => &["advance clock", "set clock thunk", "set clock"],
            Action::Spawn(_) => &[
                "vehicle spawner",
                "model lookup",
                "cheat vehicle 7",
                "cheat vehicle 10",
            ],
            Action::Cash(_) => &[
                "player inventory",
                "cash count",
                "cash item",
                "reward grant",
                "reward transaction",
                "reward lookup",
                "reward request",
                "reward package",
            ],
        }
    }
}

/// The checks everything needs: the queue and the player.
const ALWAYS: [&str; 4] = ["task queue", "closure copy", "empty function", "player ped"];

/// `[+0xab56e38]`: the player's ped.
pub(super) const PLAYER_PED: usize = 0xab5_6e38;
/// `[+0xab760c8]`: the player's (current) vehicle.
const PLAYER_VEHICLE: usize = 0xab7_60c8;
/// The id of an entity, in it.
pub(super) const ENTITY_ID: usize = 0x9c;
/// The task queue the game's cheats go to.
const PHASE: i32 = 4;

/// `+0x2e5b80(phase, closure)`: runs the closure on the game's task queue
/// `phase` (at once when the thread has no queues, or is in that phase).
const RUN_IN_PHASE: usize = 0x2e_5b80;
/// `+0xab56e40[phase]`: the phase whose queue the queue function takes
/// when the thread has none of its own for `phase` (-1: none; then it runs
/// the closure at once).
const PHASE_FALLBACK: usize = 0xab5_6e40;
/// A closure's manager that copies a 4-byte capture.
const COPY_U32: usize = 0x13b_41f0;
/// `ret`.
const NOTHING: usize = 0x4380;
const HEAL_GUARD: usize = 0x4e3_fa30;
const REFILL_HEALTH: usize = 0x2b8_3c90;
const HEALTH_OF: usize = 0x1a5_96c0;
const SET_WANTED: usize = 0x236_7480;
const WANTED_UP: usize = 0x236_7300;
const WANTED_DOWN: usize = 0x236_7cb0;
const WANTED_OF: usize = 0x4f6_8b80;
/// The wanted level in the component [`WANTED_OF`] gives.
const WANTED_LEVEL: usize = 0x5f2c;
const REPAIR_VEHICLE: usize = 0x1d1_b1c0;
const VEHICLE_PARTS: usize = 0x505_72a0;
const REPAIR_PART: usize = 0x3d2_e580;
const NEXT_WEATHER: usize = 0x237_20a0;
const WEATHER_FROM: usize = 0xab4_6190;
const WEATHER_TO: usize = 0xab4_6194;
/// `+0x30139e0(hours, minutes, seconds)`: the clock moved on to that time
/// (a day later when it is earlier than now), then set (`+0x1ab9b20`, its
/// thunk `+0x3013920`). Scripts reach it through `+0x3cde620`.
const ADVANCE_CLOCK: usize = 0x301_39e0;
/// The clock's time of day: hours, minutes, seconds (u32 each).
const CLOCK_TIME: usize = 0xab5_cdd0;

/// `+0x3011d30(model hash)`: the dormant cheats' vehicle spawner (cheats
/// 7-15 of the table at `+0x63b6d10` call it with a 64-bit model hash). It
/// looks the model up ([`MODEL_LOOKUP`]), asks for it to be loaded at once
/// (`+0x3b25440`) and, when the pool [`SPAWN_POOL`] has more than 4 free
/// slots and the model is loaded, has the vehicle made (`+0x7920b0`) 10 m
/// in front of the player (the ped's forward vector, +0x50, times 10) and
/// 2 m up. It starts with the cheats' per-frame notice `+0x30119a0` (an
/// interface of `[+0xa922f98]`, its vtable +0x30 then +0x180, at most once
/// a frame; what it records was not traced).
const SPAWN_VEHICLE: usize = 0x301_1d30;
/// `+0x0bf810(hash, &index, 0)`: the model registry's lookup (the hash map
/// at `+0x76d5cd0`): the model index (low 22 bits; all ones: none) and the
/// model's info (`+0x4e929d0`), or null.
const MODEL_LOOKUP: usize = 0x0b_f810;
/// A model index that names no model.
const NO_MODEL: u32 = 0x3f_ffff;
/// `[+0xabbe8c8]`: the pool the spawner checks: it spawns only while +0xc
/// minus +0x10 (u32 each) is more than 4.
const SPAWN_POOL: usize = 0xabb_e8c8;
/// A byte that, when set, stops cheats 7 and 10 (their wrappers' guard).
const SPAWN_BLOCKED: usize = 0x98f_78a9;
/// A vehicle's kind (a byte); cheats 7 and 10 do nothing while the
/// player's vehicle's is 12-14.
const VEHICLE_KIND: usize = 0xfa;

/// One of the game's cheat vehicles: its cheat number, its wrapper in the
/// cheat table (compared at load: it holds the hash), the model hash, and
/// whether the wrapper guards it ([`SPAWN_BLOCKED`], [`VEHICLE_KIND`]).
#[allow(dead_code)]
struct CheatVehicle {
    number: u8,
    wrapper: usize,
    hash: u64,
    guarded: bool,
}

/// The cheat vehicles, in the order of `the window` (cheat 12,
/// `+0x30133e0`, spawns 7's model and is left out).
const VEHICLES: [CheatVehicle; 8] = [
    CheatVehicle {
        number: 7,
        wrapper: 0x301_1ce0,
        hash: 0x1d27_91ce_e56c_976b,
        guarded: true,
    },
    CheatVehicle {
        number: 8,
        wrapper: 0x301_3300,
        hash: 0x3b9b_283a_5603_d341,
        guarded: false,
    },
    CheatVehicle {
        number: 9,
        wrapper: 0x301_3330,
        hash: 0x4e86_41a5_68ee_2d15,
        guarded: false,
    },
    CheatVehicle {
        number: 10,
        wrapper: 0x301_3360,
        hash: 0x71c4_65a1_4056_5342,
        guarded: true,
    },
    CheatVehicle {
        number: 11,
        wrapper: 0x301_33b0,
        hash: 0xc39f_87f8_ecbd_a3fb,
        guarded: false,
    },
    CheatVehicle {
        number: 13,
        wrapper: 0x301_3410,
        hash: 0x76e8_a9ba_e0c0_7d92,
        guarded: false,
    },
    CheatVehicle {
        number: 14,
        wrapper: 0x301_3440,
        hash: 0x53b4_cee6_bf57_a0ac,
        guarded: false,
    },
    CheatVehicle {
        number: 15,
        wrapper: 0x301_3470,
        hash: 0x10d3_23d5_55ac_74db,
        guarded: false,
    },
];

/// `+0x2ede700()`: the player's inventory (`+0x4dd470(player id)`), or
/// null. Its vtable slot 1 gives its id (what `+0x3d5e030` passes on).
const PLAYER_INVENTORY: usize = 0x2ed_e700;
/// `+0x2ee6510(inventory id, area)`: how much cash (item [`CASH_ITEM`],
/// set at `+0x2ee6540`) the inventory holds in an area (`+0xb1ef00`).
const CASH_IN: usize = 0x2ee_6510;
/// The cash item (also what prices are paid in, `+0x2ee6090`).
const CASH_ITEM: u32 = 0x7c40_7083;
/// The areas the game's own payments read cash from (`+0x3d5e030`: the
/// first, then the second).
const CASH_AREAS: [u32; 2] = [0x96f2_de61, 0x545a_a73a];
/// `+0x1bdfa40(inventory, &transaction id, &request, &flags)`: hands a
/// reward-package request to the inventory as a transaction (`+0x1bdfab0`,
/// then `+0xdaac10`); how `+0x332fdd0` gives the player a package.
const GRANT_REWARD: usize = 0x1bd_fa40;
/// The reward request's vtable; its transaction (`+0x1ce8d10`) checks the
/// package and adds its outputs to the inventory.
const REWARD_REQUEST: usize = 0x670_ed20;
/// The request's reason, as `+0x332fdd0` passes it.
const REWARD_REASON: u32 = 0x43b7_248b;
/// `[+0xabb81f8]`: the reward packages: +0x18 the entries (0x70 bytes,
/// sorted by id at +0, the package at +8), +0x20 their count (u16), as
/// `+0x312600` reads them.
const REWARD_PACKAGES: usize = 0xabb_81f8;
/// `[+0xab3cd80]`: the transaction id a refused transaction gets.
const NO_TRANSACTION: usize = 0xab3_cd80;
/// At most how many packages one click of Add cash gives.
const CASH_MAX_GRANTS: i64 = 1_000;
/// God mode refills the health at most this often.
const GOD_EVERY: Duration = Duration::from_millis(250);

/// Code of the game's, compared at load: what, where, the bytes (hex).
struct Check {
    what: &'static str,
    at: usize,
    hex: &'static str,
}

const CHECKS: [Check; 39] = [
    // Its first instructions, with the TLS index and the per-thread queues
    // (TLS slot 0 + 0x1400).
    Check {
        what: "task queue",
        at: RUN_IN_PHASE,
        hex: "41565657534883ec484889d78b059a2fb20665488b14255800000089ce488b04c280b808000000007505e8e55d2f0565488b042558000000488b08488b810014",
    },
    Check {
        what: "closure copy",
        at: COPY_U32,
        hex: "4885c974048b028901c3",
    },
    Check {
        what: "empty function",
        at: NOTHING,
        hex: "c3",
    },
    // The cheats' "cheat used" mark, which loads the player's ped global.
    Check {
        what: "player ped",
        at: 0x301_19a0,
        hex: "4883ec28488b058d54b4074885c074264883782000741f8b05cf1d93073b05150fef047411e8060b32008b05bc1d93078905020fef044883c428c3",
    },
    // The heal cheat's start: the player's ped, its id, the guard.
    Check {
        what: "heal cheat",
        at: 0x301_19e0,
        hex: "5657534883ec20488b354a54b4074885f6740f8b8e9c000000e832e0e20184c074084883c4205b5f5ec3",
    },
    Check {
        what: "heal guard",
        at: HEAL_GUARD,
        hex: "564883ec20e84681f7ff4885c0750e4885c00f95c020c84883c4205ec3488b48204889c6e80700000089c14889f0ebdf",
    },
    Check {
        what: "health refill",
        at: REFILL_HEALTH,
        hex: "4883ec2831d2e8255aedfe4885c0740c4889c14883c428e9046bcefe904883c428c3",
    },
    Check {
        what: "health component",
        at: HEALTH_OF,
        hex: "56534883ec284889ce8b899c00000089d380f301e867ff5e034885c00f95c108d974184885c0740f488b4020488b40684883c4285b5ec331c0ebf5488b0d2ed70f094889f2e8f6840000ebd7",
    },
    // The refill's start: it reads the component's +0x38 and +0x40.
    Check {
        what: "health values",
        at: 0x186_a7b0,
        hex: "41565657534883ec48c5f8297c2430c5f829742420c5fa107138c5fa1079404889cee8a91c07ff48",
    },
    Check {
        what: "set wanted level",
        at: SET_WANTED,
        hex: "4157415641554154565755534881ecd80100004889ce85d20f84f90000004885f60f84700200008b9e9c000000408aac",
    },
    // With the read of the level at +0x5f2c.
    Check {
        what: "raise wanted level",
        at: WANTED_UP,
        hex: "4157415641554154565755534883ec584885c90f84540100004889cf8b899c000000e85918c0024885c00f843d0100008b982c5f00004889f931d2e83040f8fd",
    },
    Check {
        what: "lower wanted level",
        at: WANTED_DOWN,
        hex: "4157415641554154565755534883ec584885c90f843e0100004889cf8b899c000000e8a90ec0024885c00f8427010000",
    },
    Check {
        what: "wanted component",
        at: WANTED_OF,
        hex: "89c82500003e003d00000600753a81e1ffff01000faf0d3163c505488b053663c50583c14a0fb70448483dffff00007417488b0d3063c505480faf81a8040000480381a0040000c331c0c3",
    },
    // The heal cheat's vehicle part: the global, the repair, the parts loop.
    Check {
        what: "vehicle repair cheat",
        at: 0x301_1a91,
        hex: "488b3d3046b6074885ff74444889f9e81b97d0fe8b8f9c000000e8f05704024885c0742c8b88c40000004885c97421488bb8c800000048c1e102488d1c894889f9e8a9cad1004883c7144883c3ec75ee",
    },
    Check {
        what: "vehicle repair",
        at: REPAIR_VEHICLE,
        hex: "564883ec204889ce8b899c000000e86de432034885c074084889c1e8e0911d044889f14883c4205ee973a7e403",
    },
    Check {
        what: "vehicle parts",
        at: VEHICLE_PARTS,
        hex: "89c82500003e003d00000400753a81e1ffff01000faf0d296db605488b052e6db60583c1120fb70448483dffff00007417488b0d286db605480faf812801000048038120010000c331c0c3",
    },
    Check {
        what: "part repair",
        at: REPAIR_PART,
        hex: "c5fa1009e9f7c331fc",
    },
    // All of it: it writes the weather types it reads back.
    Check {
        what: "next weather",
        at: NEXT_WEATHER,
        hex: "565753c5fa1005ed407d08c5fa100d294ec50331c04c8d1dc43d7d08c5f82ec80f96c031d231ff418b848310030000ffc0f735a93d7d08448b151e417d088b353c3e7d084189d18d4eff4589d0428d040131d2f7f64863c2420fb69418a40000004139d175114963d8420fb6941ba40000004139d1746041ffc031d2ffc74489c0f7f64189d039f776c331c0c5f82ec80f97c031d231ff4129c24101f24489d0f7f64189d031c04963d8420fb6941ba40000004139d1741341ffc0ffc04139f0440f44c739f076df4963d84401c131d289c8f7f64863c24489057e407d08420fb68418a4000000890503407d08420fb6841ba40000008905f83f7d085b5f5ec3",
    },
    // All of it: the clock's time it compares (+0xab5cdd0), the day step,
    // the set through its thunk.
    Check {
        what: "advance clock",
        at: ADVANCE_CLOCK,
        hex: "4156565755534883ec304489c689d789cb4c8d7424204c89f189da4189f84189f1e8ba7dea01488d0dc393b407e87e7eea014c89f189c5e8747eea0139e87d11488d0d9993b407ba01000000e87f96190289d989fa4189f0e8e3feffff904883c4305b5d5f5e415ec3",
    },
    Check {
        what: "set clock thunk",
        at: 0x301_3920,
        hex: "e9fb61aafe",
    },
    Check {
        what: "set clock",
        at: 0x1ab_9b20,
        hex: "5657534883ec50c5fc100591320a094589c14189d089ca488d742430488d0d8d320a09488d3d76320a09c5fc1106c744242000000000c5f877e8c21b4003c605",
    },
    // The spawner up to its read of the player: the model lookup, the
    // per-frame notice, the pool it checks ([`SPAWN_POOL`] at +0x5f).
    Check {
        what: "vehicle spawner",
        at: SPAWN_VEHICLE,
        hex: "564881ece0070000c5f829b424d0070000488d74242c4531c04889f2c706ffff3f00e8b9da0afd8b06f7d0a9ffff3f000f8420020000e835fcffff8b0dbf14a803e85aeedb014885c074144889c131d2e85b8a9dfd810da114a803ffff0100488b0532cbba078b480c2b481083f9050f82e10100008b54242c488d7424284889f1e88a36b1004889f1e80237b10084c00f84b6010000488b056b50b407",
    },
    Check {
        what: "model lookup",
        at: MODEL_LOOKUP,
        hex: "565755534885c9744b448b15b46461074d85d2743f4989d14889c831d249f7f24c8d1599646107486bd258428b44120c4885c0741f4a8d54120848c1e0034c8b",
    },
    // Each cheat vehicle's wrapper, all of it: its guard (7 and 10), the
    // hash it passes, its number.
    Check {
        what: "cheat vehicle 7",
        at: 0x301_1ce0,
        hex: "4883ec28803dbe5b8e06007518488b05d443b6074885c074118a80fa00000004f43c0373054883c428c348b96b976ce5ce91271de817000000b907000000baffffffff4883c428e934feffff",
    },
    Check {
        what: "cheat vehicle 8",
        at: 0x301_3300,
        hex: "4883ec2848b941d303563a289b3be81deaffffb908000000baffffffff4883c428e93ae8ffff",
    },
    Check {
        what: "cheat vehicle 9",
        at: 0x301_3330,
        hex: "4883ec2848b9152dee68a541864ee8ede9ffffb909000000baffffffff4883c428e90ae8ffff",
    },
    Check {
        what: "cheat vehicle 10",
        at: 0x301_3360,
        hex: "4883ec28803d3e458e06007518488b05542db6074885c074118a80fa00000004f43c0373054883c428c348b942535640a165c471e897e9ffffb90a000000baffffffff4883c428e9b4e7ffff",
    },
    Check {
        what: "cheat vehicle 11",
        at: 0x301_33b0,
        hex: "4883ec2848b9fba3bdecf8879fc3e86de9ffffb90b000000baffffffff4883c428e98ae7ffff",
    },
    Check {
        what: "cheat vehicle 13",
        at: 0x301_3410,
        hex: "4883ec2848b9927dc0e0baa9e876e80de9ffffb90d000000baffffffff4883c428e92ae7ffff",
    },
    Check {
        what: "cheat vehicle 14",
        at: 0x301_3440,
        hex: "4883ec2848b9aca057bfe6ceb453e8dde8ffffb90e000000baffffffff4883c428e9fae6ffff",
    },
    Check {
        what: "cheat vehicle 15",
        at: 0x301_3470,
        hex: "4883ec2848b9db74ac55d523d310e8ade8ffffb90f000000baffffffff4883c428e9cae6ffff",
    },
    // All of it: the player's ped, its id, the inventory lookup.
    Check {
        what: "player inventory",
        at: PLAYER_INVENTORY,
        hex: "488b053187c7074885c0740b8b889c000000e959ed5ffd31c0c3",
    },
    Check {
        what: "cash count",
        at: CASH_IN,
        hex: "564883ec2089d689ca488b0db8c6a307e8aba6fdff4889c189f24883c4205ee90c000000",
    },
    // Where the count jumps to: the cash item, then the item count.
    Check {
        what: "cash item",
        at: 0x2ee_6540,
        hex: "4189d0ba8370407ce9b389c3fd",
    },
    // All of it: the flags it adds (2), the refused id it gives.
    Check {
        what: "reward grant",
        at: GRANT_REWARD,
        hex: "41565657534883ec284d89ce4c89c74889d64889cbe886643f0384c074154889d9e8fa9754fe4883380074254883780800741e458a0e4889d94889f24989f84180c9024883c4285b5f5e415ee91f0000008b05e9d2f50889064883c4285b5f5e415ec3",
    },
    // Its start: the request copied, the reward request's vtable.
    Check {
        what: "reward transaction",
        at: 0x1bd_fab0,
        hex: "41574156415541545657534881ec80000000c5f82974247044884c242f4889cfc5c857f64889d6498b4008498b480d488944243848894c243d488d0d30f2b204",
    },
    // All of it: the packages' entries (+0x18, 0x70 bytes), count (+0x20).
    Check {
        what: "reward lookup",
        at: 0x31_2600,
        hex: "4885c9744c440fb741204d85c07442488b49184d89c24d89c14889c849d1e94d6bd97042391418730b49f7d14a8d4418704d01d14d89ca4d85c97fe04d6bc0704c01c14839c87409391075054883c008c331c0c3",
    },
    // How the game builds the request (inside `+0x332fdd0`): the table,
    // the vtable, the reason, the package at +0x18, the rest zero.
    Check {
        what: "reward request",
        at: 0x332_fe45,
        hex: "488b0dac8388074889c389ea488d05c8ee3d03c5f857c048c744243000000000c74424388b24b743c644243c004889442428896c2440c5fc11442444c744246400000000c5f877e86f27fefc4885c0",
    },
    // The package transaction's start: the package from the request +0x18,
    // looked up in the table.
    Check {
        what: "reward package",
        at: 0x1ce_8d10,
        hex: "4157415641554154565755534881ec98010000c5f829b42480010000488d05eddbec084889cf4d89ce4c89c689d548898424880000008b591889d9e870641e018b1085d274244889f1c5f828b424800100004881c4980100005b5d5f5e415c415d415e415fe986ce1c01488b0d77f4ec0889dae8789862fe4885c00f84f80600",
    },
];

/// `+0x4e929d0(index)`: a model's info from its index (the registry lookup's tail): the
/// bitmap of models there `[+0x76d5cc0]`, the infos `[+0x76d5c98]`, `stride` apart
/// (`[+0x76d5ca0]`, u32).
const MODEL_INFO: usize = 0x4e9_29d0;
const MODEL_BITMAP: usize = 0x76d_5cc0;
const MODEL_INFOS: usize = 0x76d_5c98;
const MODEL_STRIDE: usize = 0x76d_5ca0;
/// The model registry (`+0x0bf810` reads it): the bucket count (u32) at +4 of the table; bucket
/// `i` at `table + i * 0x58`: +0xc its key count (u32), +0x10 its keys (u64 hashes), +0x20 the
/// model indices (u32, same order).
const MODEL_TABLE: usize = 0x76d_5cd0;
const BUCKET: usize = 0x58;
/// A model info: what kind of model (`& 7`; 5 a vehicle), and a vehicle's type (u32).
const MODEL_KIND: usize = 0x99;
const MODEL_KIND_VEHICLE: u8 = 5;
const VEHICLE_TYPE: usize = 0x1dc;
/// A vehicle model info's class (a byte, `& 0x1f`: the game's `eVehicleClass`, 0 compact to 29 pickup), as
/// `GET_VEHICLE_CLASS_FROM_NAME` (`+0x4aac230`) reads it.
const VEHICLE_CLASS: usize = 0x3da;
/// A class not read.
pub const NO_CLASS: u32 = u32::MAX;

/// The bytes of [`MODEL_INFO`], all of it: the globals it reads.
const MODEL_INFO_HEX: &str = "81e1ffff3f0081f9ffff3f00743b488b05db32840289ca4189c9c1ea034183e107440fb60410488b059b3284024885c00f94c2450fa3c8731784d275170faf0d8c328402488b0408c3b9ffffffffebbeb201ebe531c0c3";

// ---------------------------------------------------------------- memory

/// `n` (1 to 8) bytes of our own process at `address`, as a little-endian number, if they can
/// be read.
pub(super) fn peek(address: usize, n: usize) -> Option<u64> {
    let b = read(address, n)?;
    let mut v = [0u8; 8];
    v[..n].copy_from_slice(&b);
    Some(u64::from_le_bytes(v))
}

/// `n` bytes of our own process at `at`, if they can be read.
pub(super) fn read(at: usize, n: usize) -> Option<Vec<u8>> {
    use windows_sys::Win32::System::Diagnostics::Debug::ReadProcessMemory;
    use windows_sys::Win32::System::Threading::GetCurrentProcess;
    if at < 0x1_0000 {
        return None;
    }
    let mut out = vec![0u8; n];
    let mut done = 0usize;
    // SAFETY: the kernel copies at most `n` bytes into `out`, and fails where there is nothing
    // to read.
    let ok = unsafe {
        ReadProcessMemory(
            GetCurrentProcess(),
            at as *const _,
            out.as_mut_ptr().cast(),
            n,
            &mut done,
        )
    };
    (ok != 0 && done == n).then_some(out)
}

/// `hex` as bytes.
fn bytes(hex: &str) -> Vec<u8> {
    (0..hex.len() / 2)
        .filter_map(|i| u8::from_str_radix(hex.get(2 * i..2 * i + 2)?, 16).ok())
        .collect()
}

/// Whether `live` is `expected` as the loader leaves the game's code: each `mov r64, gs:[0x58]`
/// of `expected` (`65 REX 8B ModRM 25 58 00 00 00`, the TLS array's load) may have become
/// something else of the same length in `live` (`larp_loader::tls` turns it into a call).
fn same_as_loaded(live: &[u8], expected: &[u8]) -> bool {
    if live.len() != expected.len() {
        return false;
    }
    let mut i = 0;
    while i < expected.len() {
        let tls_load = i + 9 <= expected.len()
            && expected[i] == 0x65
            && expected[i + 2] == 0x8b
            && expected[i + 4..i + 9] == [0x25, 0x58, 0x00, 0x00, 0x00];
        if tls_load {
            i += 9;
            continue;
        }
        if live[i] != expected[i] {
            return false;
        }
        i += 1;
    }
    true
}

// ---------------------------------------------------------------- state

/// The image the trainer acts on (0: not installed).
static BASE: AtomicUsize = AtomicUsize::new(0);
/// The checks whose code differs (set once, at install).
static DIFFER: OnceLock<Vec<&'static str>> = OnceLock::new();
/// Whether the task-queue hook is in.
static HOOKED: AtomicBool = AtomicBool::new(false);
/// What waits for the game's update.
static QUEUE: Mutex<VecDeque<Action>> = Mutex::new(VecDeque::new());
static WAITING: AtomicBool = AtomicBool::new(false);
/// When a closure was last handed to the game (ms since start; 0: none on its way).
static HANDED: AtomicU64 = AtomicU64::new(0);
/// The switches the update keeps doing.
static GOD: AtomicBool = AtomicBool::new(false);
static NEVER: AtomicBool = AtomicBool::new(false);
static REPAIR: AtomicBool = AtomicBool::new(false);
static TICK_LAST: AtomicU64 = AtomicU64::new(0);
/// The wanted level kept (-1: none).
static HOLD: AtomicI32 = AtomicI32::new(-1);
/// Whether the game is running what was handed to it (on any thread): what it runs may wait for
/// the game's loading, and the game runs other queued work meanwhile, ours too; ours must not
/// start again inside itself (two vehicle spawns inside each other wait for each other forever).
static RUNNING: AtomicBool = AtomicBool::new(false);
/// When the last vehicle was asked of the game's spawner (ms), and whether one waits.
static SPAWN_LAST: AtomicU64 = AtomicU64::new(0);
static SPAWN_WAITING: AtomicBool = AtomicBool::new(false);
static REPAIR_LAST: AtomicU64 = AtomicU64::new(0);
/// What the game did last, whether it went well, and a number changed with it (the window
/// paints again when it changes).
static STATUS: Mutex<(String, bool)> = Mutex::new((String::new(), true));
static STATUS_SEQ: AtomicU64 = AtomicU64::new(0);

fn millis() -> u64 {
    static START: OnceLock<std::time::Instant> = OnceLock::new();
    START
        .get_or_init(std::time::Instant::now)
        .elapsed()
        .as_millis() as u64
        + 1
}

pub(super) fn say_pub(text: impl Into<String>, ok: bool) {
    say(text, ok);
}

fn say(text: impl Into<String>, ok: bool) {
    let text = text.into();
    tracing::debug!(ok, what = %text, "trainer");
    *STATUS.lock().unwrap_or_else(|e| e.into_inner()) = (text, ok);
    STATUS_SEQ.fetch_add(1, Relaxed);
}

/// What the game did last, whether it went well, and its number.
pub fn status() -> (String, bool, u64) {
    let s = STATUS.lock().unwrap_or_else(|e| e.into_inner()).clone();
    (s.0, s.1, STATUS_SEQ.load(Relaxed))
}

/// Whether the switches are on.
pub fn god() -> bool {
    GOD.load(Relaxed)
}
pub fn never_wanted() -> bool {
    NEVER.load(Relaxed)
}
pub fn auto_repair() -> bool {
    REPAIR.load(Relaxed)
}
/// The wanted level kept, if one is.
pub fn held_wanted() -> Option<u8> {
    u8::try_from(HOLD.load(Relaxed)).ok()
}

/// Why `action` cannot be made, if it cannot.
pub fn refused(action: Action) -> Option<String> {
    if BASE.load(Relaxed) == 0 || !HOOKED.load(Relaxed) {
        return Some(
            "O trainer não se ligou ao jogo (veja no log as linhas \"trainer\").".to_owned(),
        );
    }
    let differ = DIFFER.get()?;
    let bad: Vec<&str> = ALWAYS
        .iter()
        .chain(action.needs())
        .copied()
        .filter(|n| differ.contains(n))
        .collect();
    (!bad.is_empty()).then(|| format!("Indisponível nesta versão do jogo ({}).", bad.join(", ")))
}

/// Asks the game for `action` on its next update.
pub fn ask(action: Action) {
    if let Some(why) = refused(action) {
        say(why, false);
        return;
    }
    // The switches show their new state at once; the update keeps to it.
    match action {
        Action::God(on) => GOD.store(on, Relaxed),
        Action::NeverWanted(on) => NEVER.store(on, Relaxed),
        Action::AutoRepair(on) => REPAIR.store(on, Relaxed),
        Action::HoldWanted(level) => HOLD.store(level.map_or(-1, i32::from), Relaxed),
        Action::Spawn(_) => {
            if SPAWN_WAITING.load(Relaxed)
                || millis().saturating_sub(SPAWN_LAST.load(Relaxed)) < 1_500
            {
                say(
                    "Aguarde: o veículo anterior ainda está sendo criado.",
                    false,
                );
                return;
            }
            SPAWN_WAITING.store(true, Relaxed);
        }
        _ => {}
    }
    QUEUE
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .push_back(action);
    WAITING.store(true, Relaxed);
    say("Enviado ao jogo…", true);
}

/// A vehicle whose model the companion has loaded: queued at once (the wait between vehicles
/// is for clicks, and this one was clicked before its model was there).
pub fn spawn_loaded(hash: u64) {
    SPAWN_WAITING.store(true, Relaxed);
    QUEUE
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .push_back(Action::Spawn(hash));
    WAITING.store(true, Relaxed);
}

fn ticking() -> bool {
    CASH_BUSY.load(Relaxed)
        || GOD.load(Relaxed) || NEVER.load(Relaxed) || REPAIR.load(Relaxed) || HOLD.load(Relaxed) >= 0
}

// ---------------------------------------------------------------- install

/// Compares the game's code and hooks its task-queue function (build 1.0.2.1; another build is
/// left alone and said so).
///
/// # Safety
/// `base` is the mapped title image, its TLS loads already redirected, before title code runs.
pub unsafe fn install(base: usize) {
    if base == 0 || BASE.swap(base, Relaxed) != 0 {
        return;
    }
    let mut differ: Vec<&'static str> = Vec::new();
    let checks = CHECKS.iter().map(|c| (c.what, c.at, c.hex)).chain([(
        "model info",
        MODEL_INFO,
        MODEL_INFO_HEX,
    )]);
    for (what, at, hex) in checks {
        let expected = bytes(hex);
        if !read(base + at, expected.len()).is_some_and(|live| same_as_loaded(&live, &expected)) {
            tracing::info!(
                what,
                at = format_args!("{at:#x}"),
                "trainer: the game's code differs from the expected"
            );
            differ.push(what);
        }
    }
    let queue_ok = !differ.contains(&"task queue");
    let _ = DIFFER.set(differ.clone());
    if !queue_ok {
        tracing::info!("trainer: not hooked (the task queue's code differs: another build?)");
        return;
    }
    super::aimscan::start(base);
    // SAFETY: by the caller.
    unsafe { super::companion::install(base) };
    // push r14 ; push rsi ; push rdi ; push rbx ; sub rsp, 48h
    const PROLOGUE: [u8; 9] = [0x41, 0x56, 0x56, 0x57, 0x53, 0x48, 0x83, 0xec, 0x48];
    // SAFETY: the function's first whole instructions, compared just above; no title code runs.
    match unsafe {
        larp_loader::callhook::hook_entry(base + RUN_IN_PHASE, &PROLOGUE, queue_entered)
    } {
        Ok(()) => {
            HOOKED.store(true, Relaxed);
            tracing::info!(differ = ?differ, "trainer: hooked the game's task queue (F11)");
        }
        Err(e) => tracing::warn!(error = %e, "trainer: the task queue could not be hooked"),
    }
}

/// The game's task-queue function was entered (by a thread with the game's queues). Only an
/// atomic load or two unless something waits: the game calls it very often.
unsafe extern "C" fn queue_entered(_regs: *mut larp_loader::callhook::Regs) {
    let waiting = WAITING.load(Relaxed);
    let every = if GOD.load(Relaxed) {
        0
    } else {
        GOD_EVERY.as_millis() as u64
    };
    let tick = ticking() && millis().saturating_sub(TICK_LAST.load(Relaxed)) >= every;
    if !waiting && !tick {
        return;
    }
    thread_local! {
        static INSIDE: std::cell::Cell<bool> = const { std::cell::Cell::new(false) };
    }
    if INSIDE.with(|i| i.replace(true)) {
        return;
    }
    // (A panic must not unwind into the game's code.)
    let _ = std::panic::catch_unwind(|| hand_over(tick));
    INSIDE.with(|i| i.set(false));
}

/// Hands the queue and the switches' tick to the game's queue 4 from this thread, if it has the
/// queues and nothing handed is still on its way.
fn hand_over(tick: bool) {
    let base = BASE.load(Relaxed);
    let handed = HANDED.load(Relaxed);
    if RUNNING.load(Relaxed) || handed != 0 && millis().saturating_sub(handed) < 2_000 {
        return;
    }
    if !thread_has_queues(base) {
        return;
    }
    if tick {
        TICK_LAST.store(millis(), Relaxed);
    }
    HANDED.store(millis(), Relaxed);
    let code = 1u32;
    let closure = Closure {
        data: &code,
        invoke: run,
        manage: base + COPY_U32,
        finish: base + NOTHING,
    };
    type RunInPhase = unsafe extern "system" fn(i32, *const Closure);
    // SAFETY: the game's queue function (compared at load), as its cheat entry calls it, on one
    // of its threads that has its queues; it copies the closure and the capture (by the manager)
    // before returning.
    unsafe { std::mem::transmute::<usize, RunInPhase>(base + RUN_IN_PHASE)(PHASE, &closure) };
}

/// Whether this thread has the game's task queues, so that queue 4 takes the closure for the
/// game's update instead of running it now: the title's thread-local block (`TLS array[index]`)
/// initialised (+8), its queue table (+0x1400) with an entry for the phase, or for the phase the
/// game falls back to (`+0xab56e40[phase]`).
fn thread_has_queues(base: usize) -> bool {
    let tls: usize;
    // SAFETY: reads the TEB's TLS array pointer (gs:[0x58] on x64 Windows).
    unsafe {
        std::arch::asm!("mov {}, qword ptr gs:[0x58]", out(reg) tls, options(nostack, readonly, preserves_flags))
    };
    let index = larp_loader::title_tls_index().unwrap_or(0) as usize;
    let fallback = peek(base + PHASE_FALLBACK + PHASE as usize * 4, 4).map(|v| v as u32 as i32);
    let ready = || -> Option<bool> {
        let block = peek(tls + index * 8, 8)? as usize;
        let initialised = peek(block + 8, 1)? != 0;
        let queues = peek(block + 0x1400, 8)? as usize;
        let mut queue = peek(queues + PHASE as usize * 8, 8)?;
        if queue == 0
            && let Some(other) = fallback.filter(|&f| (0..32).contains(&f))
        {
            queue = peek(queues + other as usize * 8, 8)?;
        }
        Some(initialised && queues != 0 && queue != 0)
    };
    tls != 0 && ready().unwrap_or(false)
}

/// A closure as the game's task queue takes it: the capture, the function called with it, the
/// capture's copy/destroy, and one more (`ret`).
#[repr(C)]
struct Closure {
    data: *const u32,
    invoke: extern "system" fn(*const u32),
    manage: usize,
    finish: usize,
}

/// The game's update runs what was handed to it: everything queued, then the switches' tick.
extern "system" fn run(_code: *const u32) {
    let base = BASE.load(Relaxed);
    if RUNNING.swap(true, Relaxed) {
        // Run inside a run of ours (the game ran queued work while ours waited): the queue
        // stays for the next one.
        return;
    }
    HANDED.store(0, Relaxed);
    let _ = std::panic::catch_unwind(|| {
        loop {
            let next = QUEUE.lock().unwrap_or_else(|e| e.into_inner()).pop_front();
            let Some(action) = next else { break };
            let spawn = matches!(action, Action::Spawn(_));
            match apply(base, action) {
                Ok(text) => say(text, true),
                Err(why) => say(why, false),
            }
            if spawn {
                SPAWN_LAST.store(millis(), Relaxed);
                SPAWN_WAITING.store(false, Relaxed);
                // One vehicle a run: the rest waits for the next update.
                break;
            }
        }
        let empty = QUEUE.lock().unwrap_or_else(|e| e.into_inner()).is_empty();
        WAITING.store(!empty, Relaxed);
        tick(base);
    });
    RUNNING.store(false, Relaxed);
}

// ---------------------------------------------------------------- the game's functions

type Entity = unsafe extern "system" fn(usize);
type EntityToComponent = unsafe extern "system" fn(u32) -> usize;
type SetWanted = unsafe extern "system" fn(usize, i32, u8, u8, u8);

/// The game's function at `base + at` as `T`.
///
/// # Safety
/// `at` must be one of the functions compared at load, with that signature.
unsafe fn game<T: Copy>(base: usize, at: usize) -> T {
    // SAFETY: by the caller; `T` is a function pointer type.
    unsafe { std::mem::transmute_copy::<usize, T>(&(base + at)) }
}

fn player(base: usize) -> usize {
    peek(base + PLAYER_PED, 8).unwrap_or(0) as usize
}

/// The player's wanted level, as the game's raise and lower read it.
fn wanted_level(base: usize, ped: usize) -> Option<i32> {
    let id = peek(ped + ENTITY_ID, 4)? as u32;
    // SAFETY: the game's component lookup (compared at load), on its update.
    let component = unsafe { game::<EntityToComponent>(base, WANTED_OF)(id) };
    (component != 0)
        .then(|| peek(component + WANTED_LEVEL, 4).map(|v| v as i32))
        .flatten()
}

/// The player's health and its most, from the health component.
fn health(base: usize, ped: usize) -> Option<(f32, f32)> {
    type HealthOf = unsafe extern "system" fn(usize, u8) -> usize;
    // SAFETY: the game's getter (compared at load), on its update.
    let component = unsafe { game::<HealthOf>(base, HEALTH_OF)(ped, 0) };
    if component == 0 {
        return None;
    }
    let f = |at: usize| peek(component + at, 4).map(|v| f32::from_bits(v as u32));
    Some((f(0x40)?, f(0x38)?))
}

/// Whether the game's heal may refill the player now (its own heal cheat's guard).
fn may_heal(base: usize, ped: usize) -> bool {
    let Some(id) = peek(ped + ENTITY_ID, 4) else {
        return false;
    };
    type Guard = unsafe extern "system" fn(u32) -> u8;
    // SAFETY: the heal's guard (compared at load), as the heal cheat calls it, on its update.
    unsafe { game::<Guard>(base, HEAL_GUARD)(id as u32) & 1 == 0 }
}

/// Makes `action` on the game's update; what the game did, read back.
fn apply(base: usize, action: Action) -> Result<String, String> {
    let ped = player(base);
    let needs_player = !matches!(
        action,
        Action::NextWeather
            | Action::Hour(_)
            | Action::God(false)
            | Action::NeverWanted(false)
            | Action::AutoRepair(false)
            | Action::HoldWanted(None)
    );
    if ped == 0 && needs_player {
        return Err("Nenhum jogador no mundo ainda.".to_owned());
    }
    // SAFETY (each call below): the game's own function, its bytes compared at load, with the
    // arguments its own callers pass, on the game's update (task queue 4, where its cheats run).
    match action {
        Action::Heal => {
            if !may_heal(base, ped) {
                return Err(
                    "O jogo não cura agora (morto, ou num estado que ele protege).".to_owned(),
                );
            }
            let before = health(base, ped);
            unsafe { game::<Entity>(base, REFILL_HEALTH)(ped) };
            Ok(match (before, health(base, ped)) {
                (Some((was, _)), Some((now, most))) => {
                    format!("Vida {was:.0} → {now:.0} (máx. {most:.0}).")
                }
                _ => "Vida restaurada.".to_owned(),
            })
        }
        Action::God(on) => {
            TICK_LAST.store(0, Relaxed);
            Ok(if on {
                "Imortal: ligado (vida sempre em 100%).".to_owned()
            } else {
                "Imortal: desligado.".to_owned()
            })
        }
        Action::NeverWanted(on) => {
            if on {
                unsafe { game::<SetWanted>(base, SET_WANTED)(ped, 0, 1, 1, 1) };
            }
            Ok(if on {
                "Nunca procurado: ligado.".to_owned()
            } else {
                "Nunca procurado: desligado.".to_owned()
            })
        }
        Action::Wanted(level) => set_wanted(base, ped, i32::from(level.min(5))),
        Action::HoldWanted(Some(level)) => set_wanted(base, ped, i32::from(level.min(5)))
            .map(|_| format!("Procurado travado em {}★.", level.min(5))),
        Action::HoldWanted(None) => Ok("Procurado destravado.".to_owned()),
        Action::Repair => repair_vehicle(base),
        Action::AutoRepair(on) => Ok(if on {
            "Auto-reparo: ligado (a cada 2 s).".to_owned()
        } else {
            "Auto-reparo: desligado.".to_owned()
        }),
        Action::NextWeather => {
            let types = || Some((peek(base + WEATHER_FROM, 4)?, peek(base + WEATHER_TO, 4)?));
            let before = types();
            type Step = unsafe extern "system" fn();
            unsafe { game::<Step>(base, NEXT_WEATHER)() };
            // The game's step only sets where the weather goes, blending over minutes: the
            // weather it comes from made the same, so it shows at once.
            let now = types();
            if let Some((_, to)) = now {
                // SAFETY: the game's weather (the step above writes both), on its update.
                unsafe { ((base + WEATHER_FROM) as *mut u32).write_volatile(to as u32) };
            }
            Ok(match (before, now) {
                (Some(was), Some(now)) => format!("Clima {} → {} (na hora).", was.1, now.1),
                _ => "Clima trocado.".to_owned(),
            })
        }
        Action::Hour(hour) => {
            let clock = || {
                Some((
                    peek(base + CLOCK_TIME, 4)? as u32,
                    peek(base + CLOCK_TIME + 4, 4)? as u32,
                ))
            };
            let before = clock();
            type Advance = unsafe extern "system" fn(u32, u32, u32);
            unsafe { game::<Advance>(base, ADVANCE_CLOCK)(u32::from(hour % 24), 0, 0) };
            match (before, clock()) {
                (Some(was), Some(now)) if now.0 == u32::from(hour % 24) => Ok(format!(
                    "Horário {:02}:{:02} → {:02}:{:02}.",
                    was.0, was.1, now.0, now.1
                )),
                (_, Some(now)) => Err(format!(
                    "O jogo manteve o relógio em {:02}:{:02}.",
                    now.0, now.1
                )),
                _ => Ok(format!("Horário: {:02}:00.", hour % 24)),
            }
        }
        Action::Spawn(hash) => spawn_vehicle(base, hash),
        Action::Cash(amount) => add_cash(base, amount),
    }
}

/// The wanted level made `level`: 0 by the game's clear, others a star at a time by its raise
/// and lower (what its own cheats do), reading the level back after each.
fn set_wanted(base: usize, ped: usize, level: i32) -> Result<String, String> {
    let before = wanted_level(base, ped);
    if level == 0 {
        unsafe { game::<SetWanted>(base, SET_WANTED)(ped, 0, 1, 1, 1) };
    } else {
        for _ in 0..8 {
            let Some(now) = wanted_level(base, ped) else {
                break;
            };
            if now == level {
                break;
            }
            let at = if now < level { WANTED_UP } else { WANTED_DOWN };
            // SAFETY: the game's raise or lower (compared at load), on its update.
            unsafe { game::<Entity>(base, at)(ped) };
            if wanted_level(base, ped) == Some(now) {
                break;
            }
        }
    }
    match (before, wanted_level(base, ped)) {
        (Some(was), Some(now)) if now == level => Ok(format!("Procurado {was} → {now}.")),
        (_, Some(now)) => Err(format!(
            "O jogo manteve o nível {now} (o limite dele, ou muda em instantes)."
        )),
        _ => Ok(format!("Procurado: {level}.")),
    }
}

/// The repair cheat's work: the vehicle, then each of its parts, by the game's functions.
fn repair_vehicle(base: usize) -> Result<String, String> {
    let vehicle = peek(base + PLAYER_VEHICLE, 8).unwrap_or(0) as usize;
    if vehicle == 0 {
        return Err("Você não está num veículo.".to_owned());
    }
    unsafe { game::<Entity>(base, REPAIR_VEHICLE)(vehicle) };
    let id = peek(vehicle + ENTITY_ID, 4).ok_or("o veículo não pôde ser lido")? as u32;
    let parts = unsafe { game::<EntityToComponent>(base, VEHICLE_PARTS)(id) };
    let count = if parts == 0 {
        0
    } else {
        peek(parts + 0xc4, 4).unwrap_or(0) as usize
    };
    let list = if count == 0 {
        0
    } else {
        peek(parts + 0xc8, 8).unwrap_or(0) as usize
    };
    if list != 0 {
        for i in 0..count.min(64) {
            unsafe { game::<Entity>(base, REPAIR_PART)(list + i * 0x14) };
        }
    }
    Ok("Veículo consertado.".to_owned())
}

/// The switches' work on the game's update: the wanted level cleared, the vehicle repaired every
/// 2 s, the health refilled when below its most.
fn tick(base: usize) {
    if !ticking() {
        return;
    }
    if CASH_BUSY.load(Relaxed) {
        cash_tick(base);
    }
    let ped = player(base);
    if ped == 0 {
        return;
    }
    if NEVER.load(Relaxed) && wanted_level(base, ped).is_some_and(|l| l > 0) {
        unsafe { game::<SetWanted>(base, SET_WANTED)(ped, 0, 1, 1, 1) };
    }
    let ms = millis();
    if REPAIR.load(Relaxed) && ms.saturating_sub(REPAIR_LAST.load(Relaxed)) >= 2_000 {
        REPAIR_LAST.store(ms, Relaxed);
        if peek(base + PLAYER_VEHICLE, 8).unwrap_or(0) != 0 {
            let _ = repair_vehicle(base);
        }
    }
    if let Ok(level) = u8::try_from(HOLD.load(Relaxed))
        && !NEVER.load(Relaxed)
        && wanted_level(base, ped).is_some_and(|now| now != i32::from(level))
    {
        let _ = set_wanted(base, ped, i32::from(level));
    }
    if GOD.load(Relaxed) {
        hold_health(base, ped);
    }
}

/// God mode, on each of the game's updates: the health put back at its most (written in the
/// health component, where the game's heal writes it), not while dead (0: the game's death runs).
fn hold_health(base: usize, ped: usize) {
    type HealthOf = unsafe extern "system" fn(usize, u8) -> usize;
    // SAFETY: the game's getter (compared at load), on its update.
    let component = unsafe { game::<HealthOf>(base, HEALTH_OF)(ped, 0) };
    if component == 0 {
        return;
    }
    let f = |at: usize| peek(component + at, 4).map(|v| f32::from_bits(v as u32));
    if let (Some(now), Some(most)) = (f(0x40), f(0x38))
        && now > 0.0
        && most > 0.0
        && now < most
    {
        // SAFETY: the health value the game's own heal writes, in the component it gave just
        // now, on its update.
        unsafe { ((component + 0x40) as *mut f32).write_volatile(most) };
    }
}

/// The free slots of the pool the spawner checks.
fn spawn_pool_free(base: usize) -> Option<i64> {
    let pool = peek(base + SPAWN_POOL, 8)? as usize;
    Some(peek(pool + 0xc, 4)? as u32 as i64 - peek(pool + 0x10, 4)? as u32 as i64)
}

/// Spawns the vehicle model `hash` 10 m in front of the player with the game's own spawner (the
/// one its cheat vehicles use), under its cheats' guard (not while the game's guard byte is set
/// or while in an aircraft-kind vehicle, kinds 12-14).
fn spawn_vehicle(base: usize, hash: u64) -> Result<String, String> {
    if peek(base + SPAWN_BLOCKED, 1).unwrap_or(0) != 0 {
        return Err("O jogo bloqueia veículos agora (missão ou cena).".to_owned());
    }
    let vehicle = peek(base + PLAYER_VEHICLE, 8).unwrap_or(0) as usize;
    if vehicle != 0 && peek(vehicle + VEHICLE_KIND, 1).is_some_and(|k| (12..=14).contains(&k)) {
        return Err("Saia da aeronave para criar um veículo.".to_owned());
    }
    type Lookup = unsafe extern "system" fn(u64, *mut u32, u8) -> usize;
    let mut index = NO_MODEL;
    // SAFETY: the model registry's lookup (compared at load), as the spawner calls it.
    let info = unsafe { game::<Lookup>(base, MODEL_LOOKUP)(hash, &mut index, 0) };
    if index & NO_MODEL == NO_MODEL || info == 0 {
        return Err(format!("O jogo não tem o modelo {hash:#018x} registrado."));
    }
    if peek(info + MODEL_KIND, 1).map(|k| k as u8 & 7) != Some(MODEL_KIND_VEHICLE) {
        return Err(format!("O modelo {hash:#018x} não é um veículo."));
    }
    // The spawner, finding the model not loaded, loads it there and then (`+0x59634c0`), waiting
    // for the streamer: with streamed memory full that wait does not end and the game freezes.
    // The companion loads it first, without waiting, and asks again when it is there.
    if !super::companion::model_ready(hash) {
        return if super::companion::load_vehicle(hash) {
            Ok("Carregando o modelo… o veículo aparece quando estiver pronto.".to_owned())
        } else {
            Err("Criação de veículos indisponível (os natives do jogo não conferem).".to_owned())
        };
    }
    let before = spawn_pool_free(base);
    if before.is_some_and(|free| free <= 4) {
        return Err("Veículos demais no mundo; afaste-se de alguns e tente de novo.".to_owned());
    }
    tracing::info!(
        hash = format_args!("{hash:#018x}"),
        "trainer: vehicle asked of the game's spawner"
    );
    type Spawn = unsafe extern "system" fn(u64);
    // SAFETY: the game's spawner (compared at load) with a vehicle model's hash, on its update,
    // with a player (checked above).
    unsafe { game::<Spawn>(base, SPAWN_VEHICLE)(hash) };
    let after = spawn_pool_free(base);
    tracing::info!(
        hash = format_args!("{hash:#018x}"),
        index = index & NO_MODEL,
        ?before,
        ?after,
        "trainer: vehicle spawned"
    );
    // The spawner leaves it 2 m up with its physics asleep: the companion's tick (on a script
    // thread) finds it and puts it on the ground.
    // Not a motorcycle or a bicycle (classes 8 and 13): looking one up just made with
    // GET_CLOSEST_VEHICLE crashed the game (a read at 0x650 in the native); it stays as made and
    // falls when touched.
    let class = peek(info + VEHICLE_CLASS, 1).map_or(NO_CLASS, |c| c as u32 & 0x1f);
    if matches!(class, 8 | 13) {
        tracing::info!(hash = format_args!("{hash:#018x}"), class, "trainer: a two-wheeler is left as the spawner made it");
    } else {
        super::companion::settle_vehicle(hash);
    }
    Ok(match (before, after) {
        (Some(was), Some(now)) if now < was => "Veículo criado à sua frente.".to_owned(),
        _ => "Pedido ao jogo; se nada aparecer, o modelo ainda estava carregando: clique de novo."
            .to_owned(),
    })
}

/// A reward package that gives cash and nothing else: its id, how much, and the area the cash
/// goes to.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct CashPackage {
    id: u32,
    amount: i64,
    area: u32,
}

/// The game's reward packages that give only cash.
fn cash_packages(base: usize) -> Vec<CashPackage> {
    let Some(table) = peek(base + REWARD_PACKAGES, 8).filter(|t| *t != 0) else {
        return Vec::new();
    };
    let table = table as usize;
    let (Some(entries), Some(count)) = (peek(table + 0x18, 8), peek(table + 0x20, 2)) else {
        return Vec::new();
    };
    let Some(all) = read(entries as usize, count as usize * 0x70) else {
        return Vec::new();
    };
    let u16_at = |b: &[u8], at: usize| u16::from_le_bytes([b[at], b[at + 1]]);
    let mut out = Vec::new();
    for entry in all.chunks_exact(0x70) {
        let id = u32::from_le_bytes(entry[..4].try_into().unwrap_or_default());
        let package = &entry[8..];
        if u16_at(package, 0x20) != 1
            || u16_at(package, 0x30) != 0
            || u16_at(package, 0x40) != 0
            || u16_at(package, 0x50) != 0
        {
            continue;
        }
        let outputs =
            u64::from_le_bytes(package[0x18..0x20].try_into().unwrap_or_default()) as usize;
        let Some(output) = (outputs != 0).then(|| read(outputs, 0x30)).flatten() else {
            continue;
        };
        let word =
            |at: usize| u32::from_le_bytes(output[at..at + 4].try_into().unwrap_or_default());
        let amount = word(8) as i32;
        if word(0) == CASH_ITEM && amount > 0 && word(0xc) == 0 && word(0x14) == 0 {
            out.push(CashPackage {
                id,
                amount: i64::from(amount),
                area: word(4),
            });
        }
    }
    out
}

/// The package Add cash gives: the largest at most `target`, else the smallest; and how
/// many times.
fn pick_cash_package(packages: &[CashPackage], target: i64) -> Option<(CashPackage, i64)> {
    let best = packages
        .iter()
        .filter(|p| p.amount <= target)
        .max_by_key(|p| (p.amount, std::cmp::Reverse(p.id)))
        .or_else(|| packages.iter().min_by_key(|p| (p.amount, p.id)))?;
    let times = ((target + best.amount - 1) / best.amount).clamp(1, CASH_MAX_GRANTS);
    Some((*best, times))
}

/// `n` dollars, with thousands separators.
fn dollars(n: i64) -> String {
    let digits = n.unsigned_abs().to_string();
    let mut out = String::new();
    for (i, c) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i).is_multiple_of(3) {
            out.push('.');
        }
        out.push(c);
    }
    format!("{}${out}", if n < 0 { "-" } else { "" })
}

/// A reward request as the game builds it (`+0x332fdd0`).
#[repr(C)]
struct RewardRequest {
    vtable: usize,
    zero: u64,
    reason: u32,
    flag: u8,
    pad: [u8; 3],
    package: u32,
    rest: [u32; 9],
}

/// A cash grant handed to the game and not yet seen in the balance: the game turns the request
/// into a transaction it runs on a later update, so the balance read right after is the old one;
/// some were lost (a request handed while the one before was still on its way, as logs of quick
/// clicks show), so each is checked and asked again if nothing came.
#[derive(Clone, Copy, Debug)]
struct CashWait {
    /// The balance before the grant.
    before: i64,
    /// What was asked for (what the packages add up to).
    asked: i64,
    package: CashPackage,
    times: i64,
    /// When it was handed (ms), and how many times it was asked again.
    since: u64,
    retries: u8,
}

/// The grant on its way, if one is.
static CASH_WAIT: Mutex<Option<CashWait>> = Mutex::new(None);
/// Amounts asked for while a grant was on its way (each given after the one before came).
static CASH_NEXT: Mutex<VecDeque<i64>> = Mutex::new(VecDeque::new());
/// Whether a grant waits to be seen (the tick checks it).
static CASH_BUSY: AtomicBool = AtomicBool::new(false);
/// How long a grant may take before it is asked again (ms), and how many times.
const CASH_PATIENCE: u64 = 4_000;
const CASH_RETRIES: u8 = 2;

/// The player's inventory and its id, as the game's payments take them.
fn cash_inventory(base: usize) -> Result<(usize, u32), String> {
    type Inventory = unsafe extern "system" fn() -> usize;
    type InventoryId = unsafe extern "system" fn(usize) -> u32;
    let inventory = unsafe { game::<Inventory>(base, PLAYER_INVENTORY)() };
    if inventory == 0 {
        return Err("O jogador ainda não tem inventário.".to_owned());
    }
    let id_fn = peek(inventory, 8)
        .and_then(|vtable| peek(vtable as usize + 8, 8))
        .filter(|f| *f != 0)
        .ok_or("O inventário não pôde ser lido.")?;
    // SAFETY: the inventory's vtable slot 1, its id, as the game's own payments call it.
    let id = unsafe { std::mem::transmute::<usize, InventoryId>(id_fn as usize)(inventory) };
    Ok((inventory, id))
}

/// The cash the inventory holds in the payments' areas (and the package's).
fn cash_now(base: usize, inventory_id: u32, package: &CashPackage) -> i64 {
    type CashIn = unsafe extern "system" fn(u32, u32) -> i64;
    let mut areas = CASH_AREAS.to_vec();
    if package.area != 0 && !areas.contains(&package.area) {
        areas.push(package.area);
    }
    areas
        .iter()
        .map(|area| unsafe { game::<CashIn>(base, CASH_IN)(inventory_id, *area) })
        .sum()
}

/// Hands `times` grants of `package` to the game; how many it took (not refused).
fn grant_cash(base: usize, inventory: usize, package: &CashPackage, times: i64) -> i64 {
    type Grant = unsafe extern "system" fn(usize, *mut u32, *const RewardRequest, *mut u8);
    let refused_id = peek(base + NO_TRANSACTION, 4).map(|v| v as u32);
    let request = RewardRequest {
        vtable: base + REWARD_REQUEST,
        zero: 0,
        reason: REWARD_REASON,
        flag: 0,
        pad: [0; 3],
        package: package.id,
        rest: [0; 9],
    };
    let mut taken = 0;
    for _ in 0..times {
        let mut transaction = 0u32;
        let mut flags = 0u8;
        unsafe {
            game::<Grant>(base, GRANT_REWARD)(inventory, &mut transaction, &request, &mut flags)
        };
        if Some(transaction) != refused_id {
            taken += 1;
        }
    }
    taken
}

/// Adds cash with the game's reward transaction: one grant at a time (the next waits for the
/// one before to show in the balance), checked by [`cash_tick`].
fn add_cash(base: usize, target: i64) -> Result<String, String> {
    if CASH_BUSY.load(Relaxed) {
        let mut next = CASH_NEXT.lock().unwrap_or_else(|e| e.into_inner());
        next.push_back(target.max(1));
        let queued: i64 = next.iter().sum();
        return Ok(format!(
            "Na fila: {} (entra depois do anterior).",
            dollars(queued)
        ));
    }
    let (inventory, inventory_id) = cash_inventory(base)?;
    let Some((package, times)) = pick_cash_package(&cash_packages(base), target.max(1)) else {
        return Err("Nenhuma recompensa só de dinheiro encontrada no jogo.".to_owned());
    };
    let before = cash_now(base, inventory_id, &package);
    let taken = grant_cash(base, inventory, &package, times);
    if taken == 0 {
        return Err(format!(
            "O jogo recusou o dinheiro; continua {}.",
            dollars(before)
        ));
    }
    let after = cash_now(base, inventory_id, &package);
    if after > before {
        return Ok(cash_done(before, after));
    }
    *CASH_WAIT.lock().unwrap_or_else(|e| e.into_inner()) = Some(CashWait {
        before,
        asked: package.amount * taken,
        package,
        times,
        since: millis(),
        retries: 0,
    });
    CASH_BUSY.store(true, Relaxed);
    tracing::debug!(
        before,
        asked = package.amount * taken,
        package = format_args!("{:08x}", package.id),
        taken,
        "trainer: cash handed to the game"
    );
    Ok(format!("Pedindo {} ao jogo…", dollars(package.amount * taken)))
}

fn cash_done(before: i64, after: i64) -> String {
    format!(
        "Dinheiro {} → {} (+{}).",
        dollars(before),
        dollars(after),
        dollars(after - before)
    )
}

/// On the game's update while a grant is on its way: the balance read; when it went up, said
/// (and the next amount asked for given); when nothing came in [`CASH_PATIENCE`], asked again,
/// up to [`CASH_RETRIES`] times, then said it did not come.
fn cash_tick(base: usize) {
    let Some(mut wait) = *CASH_WAIT.lock().unwrap_or_else(|e| e.into_inner()) else {
        CASH_BUSY.store(false, Relaxed);
        return;
    };
    let Ok((inventory, inventory_id)) = cash_inventory(base) else {
        return;
    };
    let now = cash_now(base, inventory_id, &wait.package);
    let finish = |text: String, ok: bool| {
        *CASH_WAIT.lock().unwrap_or_else(|e| e.into_inner()) = None;
        CASH_BUSY.store(false, Relaxed);
        say(text, ok);
        let next = CASH_NEXT.lock().unwrap_or_else(|e| e.into_inner()).drain(..).sum::<i64>();
        if next > 0 {
            match add_cash(base, next) {
                Ok(text) => say(text, true),
                Err(why) => say(why, false),
            }
        }
    };
    if now > wait.before {
        tracing::debug!(
            before = wait.before,
            now,
            asked = wait.asked,
            retries = wait.retries,
            "trainer: cash came"
        );
        finish(cash_done(wait.before, now), true);
        return;
    }
    if millis().saturating_sub(wait.since) < CASH_PATIENCE {
        return;
    }
    if wait.retries >= CASH_RETRIES {
        tracing::debug!(before = wait.before, asked = wait.asked, "trainer: cash never came");
        finish(
            format!(
                "O jogo não entregou {} (pedido {} vezes); continua {}.",
                dollars(wait.asked),
                wait.retries + 1,
                dollars(now)
            ),
            false,
        );
        return;
    }
    wait.retries += 1;
    wait.since = millis();
    let taken = grant_cash(base, inventory, &wait.package, wait.times);
    tracing::debug!(retry = wait.retries, taken, "trainer: cash asked again");
    *CASH_WAIT.lock().unwrap_or_else(|e| e.into_inner()) = Some(wait);
    say(
        format!(
            "O dinheiro não chegou; pedindo de novo ({}/{CASH_RETRIES})…",
            wait.retries
        ),
        true,
    );
}

// ---------------------------------------------------------------- vehicles

/// A vehicle model the game has registered: its hash and its type (`[info+0x1dc]`) and class
/// (`[info+0x3da]`, [`NO_CLASS`] if not read).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Model {
    pub hash: u64,
    pub kind: u32,
    pub class: u32,
}

/// The vehicle models the game has registered (reads only; none before the world is loaded),
/// the game's own cheat vehicles first.
pub fn vehicle_models() -> Vec<Model> {
    let base = BASE.load(Relaxed);
    if base == 0 {
        return Vec::new();
    }
    let info_of = |index: u32| -> Option<usize> {
        let index = (index & NO_MODEL) as usize;
        if index == NO_MODEL as usize {
            return None;
        }
        let bitmap = peek(base + MODEL_BITMAP, 8)? as usize;
        let bits = peek(bitmap + index / 8, 1)?;
        if bits >> (index % 8) & 1 == 0 {
            return None;
        }
        let infos = peek(base + MODEL_INFOS, 8)? as usize;
        let stride = peek(base + MODEL_STRIDE, 4)? as usize;
        Some(peek(infos + index * stride, 8)? as usize).filter(|&i| i != 0)
    };
    let mut out: Vec<Model> = Vec::new();
    let buckets = peek(base + MODEL_TABLE + 4, 4).unwrap_or(0) as usize;
    for b in 0..buckets.min(1 << 20) {
        let at = base + MODEL_TABLE + b * BUCKET;
        let Some(n) = peek(at + 0xc, 4)
            .map(|n| n as usize)
            .filter(|&n| n > 0 && n < 4096)
        else {
            continue;
        };
        let (Some(keys), Some(values)) = (peek(at + 0x10, 8), peek(at + 0x20, 8)) else {
            continue;
        };
        let (Some(keys), Some(values)) = (read(keys as usize, n * 8), read(values as usize, n * 4))
        else {
            continue;
        };
        for i in 0..n {
            let hash = u64::from_le_bytes(keys[i * 8..i * 8 + 8].try_into().unwrap_or_default());
            let index = u32::from_le_bytes(values[i * 4..i * 4 + 4].try_into().unwrap_or_default());
            let Some(info) = info_of(index) else { continue };
            if peek(info + MODEL_KIND, 1).map(|k| k as u8 & 7) != Some(MODEL_KIND_VEHICLE) {
                continue;
            }
            let kind = peek(info + VEHICLE_TYPE, 4).unwrap_or(u64::from(u32::MAX)) as u32;
            let class = peek(info + VEHICLE_CLASS, 1).map_or(NO_CLASS, |c| c as u32 & 0x1f);
            out.push(Model { hash, kind, class });
        }
    }
    out.sort_by_key(|m| (m.kind, m.hash));
    out.dedup_by_key(|m| m.hash);
    for v in VEHICLES.iter().rev() {
        if let Some(i) = out.iter().position(|m| m.hash == v.hash) {
            let m = out.remove(i);
            out.insert(0, m);
        }
    }
    let mut kinds: Vec<(u32, usize)> = Vec::new();
    for m in &out {
        match kinds.iter_mut().find(|k| k.0 == m.kind) {
            Some(k) => k.1 += 1,
            None => kinds.push((m.kind, 1)),
        }
    }
    let cheats: Vec<(u8, u32)> = VEHICLES
        .iter()
        .filter_map(|v| {
            out.iter()
                .find(|m| m.hash == v.hash)
                .map(|m| (v.number, m.kind))
        })
        .collect();
    tracing::info!(models = out.len(), buckets, kinds = ?kinds, cheat_vehicle_kinds = ?cheats, "trainer: vehicle models read from the game's registry");
    out
}

/// The game's own cheat number of the vehicle `hash`, if it is one of its cheat vehicles.
pub fn cheat_number(hash: u64) -> Option<u8> {
    VEHICLES.iter().find(|v| v.hash == hash).map(|v| v.number)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_checks_are_bytes_and_cover_what_is_asked() {
        for c in &CHECKS {
            assert!(!c.hex.is_empty() && c.hex.len() % 2 == 0, "{}", c.what);
        }
        let all = [
            Action::Heal,
            Action::God(true),
            Action::NeverWanted(true),
            Action::Wanted(3),
            Action::Cash(100_000),
            Action::HoldWanted(Some(2)),
            Action::Repair,
            Action::AutoRepair(true),
            Action::NextWeather,
            Action::Hour(12),
            Action::Spawn(1),
        ];
        for a in all {
            for n in ALWAYS.iter().chain(a.needs()) {
                assert!(CHECKS.iter().any(|c| c.what == *n), "{n}");
            }
        }
    }

    #[test]
    fn tls_loads_may_differ_and_nothing_else() {
        let expected = [0x90, 0x65, 0x48, 0x8b, 0x04, 0x25, 0x58, 0, 0, 0, 0xc3];
        let mut live = expected;
        live[1..10].copy_from_slice(&[0xe8, 1, 2, 3, 4, 0x90, 0x90, 0x90, 0x90]);
        assert!(same_as_loaded(&live, &expected));
        live[10] = 0xcc;
        assert!(!same_as_loaded(&live, &expected));
    }

    #[test]
    fn cash_reads_in_dollars() {
        assert_eq!(dollars(1_234_567), "$1.234.567");
        assert_eq!(dollars(-50), "-$50");
    }
}
