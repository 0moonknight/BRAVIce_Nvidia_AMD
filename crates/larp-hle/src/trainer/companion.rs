//! BRAVIce: the companion. Aim at anyone and press F2 (or hold LT (aim) and press d-pad up on a
//! pad): they join the player's group, follow, get in the car and fight beside the player, as
//! Lucia and Jason do; F2 on them again lets them go. LT + d-pad right has them wait where
//! they are or follow again; LT + d-pad down opens a menu at the top of the screen (dances, scenarios, the nearest pole or seat, the strip club's and the couple's scenes as tests); LT + d-pad left (Shift+F2) does what was chosen. (F5 to F10 are
//! larp's own keys.)
//!
//! Everything is done with the game's own script functions (natives), called as its scripts call
//! them, on one of its script threads: the handler of `PLAYER_PED_ID`, which nearly every script
//! calls every frame, is hooked at its entry (as ViceHook does: github.com/0x000NULL/vicehook),
//! and while there is something to do our tick runs there, at most every [`TICK`], always on
//! the same script thread (entity flags such as "mission entity" belong to the script that set
//! them). The natives' ids and handler offsets for 1.0.2.1 come from the community's native
//! database (github.com/VantaGTA6/natives); each handler is checked at load by the id its own
//! code names (a handler writes its 64-bit id for a negative argument count), so another build
//! refuses instead of calling the wrong code.
//!
//! The interactions are the game's own paired anim scenes, made as its scripts make them
//! (`CREATE_ANIM_SCENE` with the name's joaat, then `TASK_ENTER_ANIM_SCENE` for each ped); the
//! names are Lucia and Jason's (`INTERACTIONS`), by her gender. Which names the game knows as
//! scenes goes to the log once. While one plays the companion does not react to the player
//! (`calm`).

use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicI64, AtomicU64, AtomicUsize, Ordering::Relaxed};
use std::time::Duration;

use super::game::read;
use larp_gpu::overlay::{Band, Panel, Row, Span, Tone};

/// How often the tick may run.
const TICK: Duration = Duration::from_millis(30);
/// How often it runs with nothing asked (ms).
const IDLE_TICK: u64 = 1_000;

// ---------------------------------------------------------------- natives

/// A native's argument and result cells, as the game's script VM hands them to a handler.
#[repr(C)]
struct Ctx {
    args: *mut u64,
    ret: *mut u64,
    argc: i32,
    retc: i32,
}

type Handler = unsafe extern "system" fn(*mut Ctx);

/// A native: its name (for the log), its 64-bit id, its handler's offset in 1.0.2.1.
#[derive(Clone, Copy)]
struct Native {
    name: &'static str,
    id: u64,
    at: usize,
}

macro_rules! natives {
    ($($c:ident = $id:literal @ $at:literal;)*) => {
        $(const $c: Native = Native { name: stringify!($c), id: $id, at: $at };)*
        const ALL: &[Native] = &[$($c),*];
    };
}

natives! {
    PLAYER_PED_ID = 0x6471F11FF69D8A77 @ 0x4504480;
    GET_ID_OF_THIS_THREAD = 0x9410969FAAADA3CB @ 0x4468FF0;
    GET_ENTITY_PLAYER_IS_FREE_AIMING_AT = 0xF47CF152597E83EE @ 0x44FF1E0;
    GET_PLAYER_TARGET_ENTITY = 0x6637598F5199C222 @ 0x45014D0;
    GET_PLAYER_INTERACTION_TARGET_ENTITY = 0x3CD0DB1EC11E0857 @ 0x4501370;
    GET_PLAYER_CURRENT_FOCUS_ENTITY = 0xC60B3730990C83E4 @ 0x4500AF0;
    GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS = 0x4F1ED7B7E7660CD7 @ 0x3C0BD10;
    GET_CLOSEST_PED = 0x58807E9B3CC54789 @ 0x4BCA8C0;
    DOES_ENTITY_EXIST = 0xD1F0E9882BD42914 @ 0x3C07510;
    IS_ENTITY_A_PED = 0xD225B15A307E896E @ 0x3C0D880;
    IS_PED_HUMAN = 0x566D8862467FF9E2 @ 0x4BD0A10;
    IS_PED_MALE = 0x8B7745B99260A055 @ 0x4BD10A0;
    IS_PED_DEAD_OR_DYING = 0x7736AFC7CCE82124 @ 0x4BD0030;
    GET_ENTITY_COORDS = 0x6C660BB25792A0F9 @ 0x3C09D00;
    SET_ENTITY_AS_MISSION_ENTITY = 0xF7D1A79123E63D77 @ 0x3C12F00;
    SET_PED_AS_NO_LONGER_NEEDED = 0xC9AB631CDA6A22BD @ 0x3C12F70;
    GET_PED_GROUP_INDEX = 0x4B18598A0E9D1ECC @ 0x4BCC890;
    DOES_GROUP_EXIST = 0x060BF4418394F3DD @ 0x4BC9780;
    CREATE_GROUP = 0xF011E5C26FC8F141 @ 0x4BC8C20;
    SET_PED_AS_GROUP_LEADER = 0xAB9A0431D587E69F @ 0x4BD7AF0;
    SET_PED_AS_GROUP_MEMBER = 0x9A24CE4A60CB7F01 @ 0x4BD7B80;
    REMOVE_PED_FROM_GROUP = 0x04EB943D128BFF80 @ 0x4BD43F0;
    IS_PED_GROUP_MEMBER = 0xCB98EE6E644FE1C7 @ 0x4BD0840;
    SET_PED_CAN_TELEPORT_TO_GROUP_LEADER = 0x4C0DB9B8D1D0BDBF @ 0x4BD8430;
    SET_GROUP_SEPARATION_RANGE = 0x73011B1BBEFD387A @ 0x4BD70A0;
    GET_PED_RELATIONSHIP_GROUP_HASH = 0x9D26A0FB82422FB7 @ 0x4BCD6A0;
    SET_PED_RELATIONSHIP_GROUP_HASH = 0x7D62226D37F58B53 @ 0x4BDA5D0;
    SET_PED_COMBAT_ABILITY = 0xC94D0257389DD3F2 @ 0x3CD79C0;
    SET_PED_KEEP_TASK = 0xF043FD1068E2C789 @ 0x4BD95E0;
    CLEAR_PED_TASKS = 0xE9500D321E10C3ED @ 0x44BD630;
    TASK_STAND_STILL = 0x126CE6A66E641EC1 @ 0x44C84E0;
    TASK_GO_TO_ENTITY = 0x14F2E77D95F8EDBA @ 0x44C6440;
    TASK_FOLLOW_TO_OFFSET_OF_ENTITY = 0xCA847381CFB51BD1 @ 0x44C58A0;
    TASK_TURN_PED_TO_FACE_ENTITY = 0xEEACAC53A52DC2BF @ 0x44C87F0;
    REQUEST_ANIM_DICT = 0xCDE06B4B579D5D52 @ 0x4469DE0;
    HAS_ANIM_DICT_LOADED = 0xFF64BF35D8009017 @ 0x4469400;
    CREATE_ANIM_CLIP_NODE_FROM_DICTIONARY = 0x2D63BC57552DFC2E @ 0x4952EA0;
    PLAY_ENTITY_SCRIPTED_ANIM = 0xB818030E885E113A @ 0x44C15B0;
    IS_ENTITY_PLAYING_ANIM = 0x593B6EB7211B62A3 @ 0x3C0E3E0;
    STOP_ANIM_TASK = 0x2BF15FF56800C95E @ 0x44C41A0;
    SET_BLOCKING_OF_NON_TEMPORARY_EVENTS = 0x9268240B607556B2 @ 0x4BD5CB0;
    SET_ALLOW_AMBIENT_REACTIONS = 0x67530AF895703165 @ 0x4BD5900;
    SET_BLOCK_PED_REACTIONS = 0xB60F8316E79B116D @ 0x4BD5BE0;
    DISABLE_PED_AMBIENT_INTERACTIONS = 0x4B82B05DFBDE3A99 @ 0x44FE320;
    TASK_START_SCENARIO_IN_PLACE_HASH = 0xEDD6EAB0ADB4ABC9 @ 0x44C85F0;
    TASK_USE_NEAREST_SCENARIO_TO_COORD = 0x9991D4F1CDD40215 @ 0x44C8AD0;
    IS_PED_USING_ANY_SCENARIO = 0x7F07AEBCA854B5CF @ 0x445FC30;
    GET_SCENARIO_TYPE_OF_POINT_PED_IS_USING = 0xAA78625DD2FA8E44 @ 0x445F1E0;
    REQUEST_SCENARIO_TYPE_FOR_PED = 0x1E5C6769E414BD3C @ 0x4461110;
    HAS_SCENARIO_TYPE_LOADED = 0xD1BF6B5B6BD836B2 @ 0x445F790;
    IS_SCENARIO_ASSET_VALID = 0x96D7EF6B315A0371 @ 0x4460110;
    QUERY_PERSCHAR_INDEX_FROM_HASH = 0xCFF4391AEED220A9 @ 0x4BD3B00;
    CREATE_PERSISTENT_CHARACTER = 0x9A7C26AEB0891C98 @ 0x4BC9120;
    IS_PERSISTENT_CHARACTER_VALID = 0x6ECCAA0C7FF20C03 @ 0x4BD1F90;
    ENABLE_PERSISTENT_CHARACTER = 0x3329A2F9532FE6AC @ 0x4BC9B50;
    ALLOW_PERSCHAR_SPAWN = 0x22C463A247D0F0B6 @ 0x4BC67A0;
    SET_PERSCHAR_POSITION = 0x15D53BB6A6385290 @ 0x4BDAF40;
    FORCE_SPAWN_PERSCHAR = 0x88668B8DF3523C56 @ 0x4BCA310;
    GET_PERSCHAR_PED_INDEX = 0x9351E011CE38F58E @ 0x4BCE040;
    SET_ENTITY_COORDS = 0xF9F5FD94F97BC258 @ 0x3C13760;
    REQUEST_OUTFIT_COLLECTION = 0xF3C87E2F9F2FF6B1 @ 0x3E8F4A0;
    RELEASE_OUTFIT_COLLECTION = 0x8D7FC24751107432 @ 0x3E8EE50;
    COPY_PED_BASE_OUTFIT_TO_COLLECTION = 0x01905CE10F8F2159 @ 0x3E836B0;
    COPY_PED_OUTFIT_TO_COLLECTION = 0xB50C7619AE6B8700 @ 0x3E83710;
    FORCE_APPLY_OUTFIT_FROM_COLLECTION_TO_PED = 0x445E49C55E96BD9E @ 0x3E84630;
    IS_WAYPOINT_ACTIVE = 0x3954A11BDFD4E440 @ 0x44C0DE0;
    GET_WAYPOINT_COORDS = 0x3C0878C4D64CF2F8 @ 0x44BE440;
    START_PLAYER_TELEPORT = 0xA12259A42077DD3A @ 0x4509330;
    IS_PLAYER_TELEPORT_ACTIVE = 0x787C014AF7A11514 @ 0x4503460;
    GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS = 0xEA19D1F9563AA0E3 @ 0x4A84370;
    IS_VEHICLE_SEAT_FREE = 0x355B131B1FAD3E4E @ 0x4A8A720;
    TASK_LEAVE_ANY_VEHICLE = 0xC090DDB8AFB2AB20 @ 0x44C7440;
    TASK_ENTER_VEHICLE = 0xB92F63573DF1AF55 @ 0x4BFA020;
    IS_PED_IN_VEHICLE = 0xD86446245C11B5F8 @ 0x4BF5FA0;
    GET_VEHICLE_PED_IS_ENTERING = 0x27C85A0306D96E51 @ 0x4BF4FC0;
    GET_VEHICLE_PED_IS_USING = 0xE5D157829F6B52FE @ 0x4BF5050;
    HAS_ENTITY_BEEN_DAMAGED_BY_ANY_PED = 0xD2AD278166CB163B @ 0x3C0D050;
    GET_ENTITY_MOST_RECENT_DAMAGER = 0xE956E86716429496 @ 0x3C0A4C0;
    CLEAR_ENTITY_LAST_DAMAGE_ENTITY = 0xB23102F044E65382 @ 0x3C063A0;
    TASK_COMBAT_PED = 0xF8453B7B0E991B7B @ 0x44C4990;
    SET_PED_COMBAT_ATTRIBUTES = 0xF86A1FE660886B8C @ 0x3CD7A40;
    CREATE_ANIM_SCENE = 0x6E60C14FB1196778 @ 0x4BF3120;
    TASK_ENTER_ANIM_SCENE = 0xF9BD99BB3DCD64FD @ 0x44C4C90;
    IS_ANIM_SCENE_REGISTERED = 0x900CAA52D9109732 @ 0x4BF52F0;
    CAN_CREATE_ANIM_SCENE = 0xEE566962A01B2640 @ 0x4BF2660;
    SET_WEATHER_TYPE = 0x01F6A4A5A6E8B0E5 @ 0x3E920D0;
    GET_NEXT_WEATHER_TYPE_HASH_NAME = 0x09D5557CAEFDE2C9 @ 0x3E86810;
    GET_PREV_WEATHER_TYPE_HASH_NAME = 0x4358CD16B414BD51 @ 0x3E86EC0;
    CLEAR_WEATHER_TYPE_PERSIST = 0xECE1B51627A201A3 @ 0x3E83470;
    CLEAR_OVERRIDE_WEATHER = 0x9001C33C7F5C670E @ 0x3E830B0;
    GET_ENTITY_MODEL = 0x6DEF2C9A2589560C @ 0x3C0A460;
    GET_ENTITY_HEADING = 0x91D0AAF83DCF226A @ 0x3C09ED0;
    GET_VEHICLE_CLASS = 0xB9A1D69F41F0839E @ 0x4A862E0;
    SET_ENTITY_VISIBLE = 0x37B27ED0E86B4B03 @ 0x3C14F80;
    CREATE_PED_OUTFIT_VARIANT = 0x84FAC91ED5FE7B56 @ 0x4BC8CF0;
    GET_CLOSEST_VEHICLE = 0xC9BAE7E4AD0BA2FC @ 0x4A824C0;
    SET_VEHICLE_ON_GROUND_PROPERLY = 0xFE1F80AD8D9CCCDA @ 0x4A94020;
    PLACE_ENTITY_ON_GROUND_PROPERLY = 0x6188D2D66A786EC4 @ 0x3C0FBB0;
    ACTIVATE_PHYSICS = 0x0F1DF8CF8EFCEE52 @ 0x44FBB70;
    REQUEST_MODEL = 0x9DB903CF05D701C5 @ 0x4461060;
    HAS_MODEL_LOADED = 0x622A2E49ED7C4747 @ 0x44695E0;
    SET_MODEL_AS_NO_LONGER_NEEDED = 0xD742B065B5269106 @ 0x4460770;
}

/// A script entity reference: two cells, opaque. All zero: none.
#[derive(Clone, Copy, Default, PartialEq, Eq, Debug)]
struct Ent([u64; 2]);

impl Ent {
    fn some(self) -> bool {
        self.0 != [0, 0]
    }
}

/// One argument's cells.
enum Arg {
    E(Ent),
    I(i64),
    F(f32),
    B(bool),
    V(f32, f32, f32),
    P(*mut u8),
}
use Arg::{B, E, F, I, P, V};

fn cells(args: &[Arg]) -> Vec<u64> {
    let mut out = Vec::with_capacity(args.len() * 2);
    for a in args {
        match *a {
            E(e) => out.extend(e.0),
            I(i) => out.push(i as u64),
            F(f) => out.push(u64::from(f.to_bits())),
            B(b) => out.push(u64::from(b)),
            V(x, y, z) => {
                out.push(u64::from(x.to_bits()) | u64::from(y.to_bits()) << 32);
                out.push(u64::from(z.to_bits()));
            }
            P(p) => out.push(p as u64),
        }
    }
    out
}

/// The image the natives are in (0: none checked).
static BASE: AtomicUsize = AtomicUsize::new(0);

/// Calls `n` with `args`; its first `retc` result cells.
fn call(n: Native, args: &[Arg], retc: usize) -> [u64; 4] {
    let base = BASE.load(Relaxed);
    CALLING.store(
        ALL.iter().position(|x| x.id == n.id).map_or(0, |i| i + 1),
        Relaxed,
    );
    let mut a = cells(args);
    let mut ret = [0u64; 4];
    let mut ctx = Ctx {
        args: if a.is_empty() {
            std::ptr::null_mut()
        } else {
            a.as_mut_ptr()
        },
        ret: ret.as_mut_ptr(),
        argc: a.len() as i32,
        retc: retc as i32,
    };
    // SAFETY: a handler checked at load (its code names this id), called as the game's script VM
    // calls it (argument cells as the database gives them, room for the results), on a game
    // script thread (only `tick` calls, from the hooked handler).
    unsafe { std::mem::transmute::<usize, Handler>(base + n.at)(&mut ctx) };
    ret
}

fn ent(n: Native, args: &[Arg]) -> Ent {
    let r = call(n, args, 2);
    Ent([r[0], r[1]])
}

fn yes(n: Native, args: &[Arg]) -> bool {
    call(n, args, 1)[0] & 0xff != 0
}

fn coords(e: Ent) -> (f32, f32, f32) {
    let r = call(GET_ENTITY_COORDS, &[E(e), B(false)], 2);
    (
        f32::from_bits(r[0] as u32),
        f32::from_bits((r[0] >> 32) as u32),
        f32::from_bits(r[1] as u32),
    )
}

fn distance(a: Ent, b: Ent) -> f32 {
    let (p, q) = (coords(a), coords(b));
    ((p.0 - q.0).powi(2) + (p.1 - q.1).powi(2) + (p.2 - q.2).powi(2)).sqrt()
}

/// Whether the handler at `base + n.at` is `n`'s: `cmp dword [rcx+10h], 0`, a `js` to a block
/// that writes the id with `mov r64, imm64` (how every native handler of 1.0.2.1 starts).
fn handler_is(base: usize, n: Native) -> bool {
    let Some(code) = read(base + n.at, 0x40) else {
        return false;
    };
    let Some(cmp) = code
        .windows(4)
        .take(0x20)
        .position(|w| w == [0x83, 0x79, 0x10, 0x00])
    else {
        return false;
    };
    let mut target = None;
    for k in cmp + 4..(cmp + 16).min(code.len() - 6) {
        if code[k] == 0x78 {
            target = Some(base + n.at + k + 2 + (code[k + 1] as i8 as isize as usize));
            break;
        }
        if code[k] == 0x0f && code[k + 1] == 0x88 {
            let rel = i32::from_le_bytes([code[k + 2], code[k + 3], code[k + 4], code[k + 5]]);
            target = Some((base + n.at + k + 6).wrapping_add(rel as isize as usize));
            break;
        }
    }
    let Some(cold) = target.and_then(|t| read(t, 24)) else {
        return false;
    };
    (0..14).any(|k| {
        matches!(cold[k], 0x48 | 0x49)
            && (0xb8..=0xbf).contains(&cold[k + 1])
            && u64::from_le_bytes(cold[k + 2..k + 10].try_into().unwrap_or_default()) == n.id
    })
}

// ---------------------------------------------------------------- install

/// Whether the hook is in and every native checked.
static READY: AtomicBool = AtomicBool::new(false);

/// Checks the natives and hooks `PLAYER_PED_ID`'s handler (build 1.0.2.1; another build is
/// left alone and said so).
///
/// # Safety
/// `base` is the mapped title image, before title code runs.
pub(super) unsafe fn install(base: usize) {
    let differ: Vec<&str> = ALL
        .iter()
        .filter(|n| !handler_is(base, **n))
        .map(|n| n.name)
        .collect();
    if !differ.is_empty() {
        tracing::debug!(
            ?differ,
            "companion: natives differ from 1.0.2.1; not offered"
        );
        return;
    }
    BASE.store(base, Relaxed);
    find_pause(base);
    std::thread::Builder::new()
        .name("bravice-companion-watch".to_owned())
        .spawn(watch)
        .ok();
    // push rsi ; push rdi ; push rbx ; sub rsp, 30h
    const PROLOGUE: [u8; 7] = [0x56, 0x57, 0x53, 0x48, 0x83, 0xec, 0x30];
    // SAFETY: the handler's first whole instructions (compared by hook_entry); no title code
    // runs yet.
    match unsafe { larp_loader::callhook::hook_entry(base + PLAYER_PED_ID.at, &PROLOGUE, entered) }
    {
        Ok(()) => {
            READY.store(true, Relaxed);
            // The recorder of the game's own scene and scenario calls: diagnostics builds only.
            #[cfg(feature = "diagnostics")]
            // SAFETY: as this function's.
            unsafe {
                install_recorder(base)
            };
            tracing::info!(
                natives = ALL.len(),
                "companion: hooked PLAYER_PED_ID (F2)"
            );
        }
        Err(e) => tracing::warn!(error = %e, "companion: PLAYER_PED_ID could not be hooked"),
    }
}

// ---------------------------------------------------------------- recorder

/// How many calls of the game's own scripts each recorder writes to the log.
#[cfg(feature = "diagnostics")]
const RECORD: usize = 40;
#[cfg(feature = "diagnostics")]
static CREATE_SEEN: AtomicUsize = AtomicUsize::new(0);
#[cfg(feature = "diagnostics")]
static ENTER_SEEN: AtomicUsize = AtomicUsize::new(0);
#[cfg(feature = "diagnostics")]
static SCENARIO_SEEN: AtomicUsize = AtomicUsize::new(0);

/// The scenario natives as the game's scripts call them (the strip club's dancers): their cells.
#[cfg(feature = "diagnostics")]
unsafe extern "C" fn started_scenario(regs: *mut larp_loader::callhook::Regs) {
    record_scenario(regs, "TASK_START_SCENARIO_IN_PLACE_HASH", 8);
}

#[cfg(feature = "diagnostics")]
unsafe extern "C" fn nearest_scenario(regs: *mut larp_loader::callhook::Regs) {
    record_scenario(regs, "TASK_USE_NEAREST_SCENARIO_TO_COORD", 10);
}

#[cfg(feature = "diagnostics")]
fn record_scenario(regs: *mut larp_loader::callhook::Regs, which: &str, cells: usize) {
    if SCENARIO_SEEN.load(Relaxed) >= 3 * RECORD || BUSY.load(Relaxed) {
        return;
    }
    // SAFETY: the hook's registers.
    let Some(a) = (unsafe { record_args(regs, cells) }) else {
        return;
    };
    let n = SCENARIO_SEEN.fetch_add(1, Relaxed);
    tracing::debug!(
        n,
        which,
        args = format_args!("{a:x?}"),
        "companion: recorded scenario"
    );
}

/// The context's argument cells, if it is a call (not an id query).
///
/// # Safety
/// `regs` are the hook's saved registers, rcx the handler's context.
#[cfg(feature = "diagnostics")]
unsafe fn record_args(regs: *mut larp_loader::callhook::Regs, n: usize) -> Option<Vec<u64>> {
    // SAFETY: as the caller says.
    let ctx = unsafe { (*regs).rcx } as *const Ctx;
    // SAFETY: the context the VM passed.
    if ctx.is_null() || unsafe { (*ctx).argc } < 0 {
        return None;
    }
    // SAFETY: the VM passed `n` cells for this native.
    let args = unsafe { (*ctx).args };
    Some((0..n).map(|i| unsafe { *args.add(i) }).collect())
}

/// `CREATE_ANIM_SCENE` as the game's scripts call it: its five arguments.
#[cfg(feature = "diagnostics")]
unsafe extern "C" fn created_scene(regs: *mut larp_loader::callhook::Regs) {
    if CREATE_SEEN.load(Relaxed) >= RECORD || BUSY.load(Relaxed) {
        return;
    }
    // SAFETY: the hook's registers.
    let Some(a) = (unsafe { record_args(regs, 5) }) else {
        return;
    };
    let n = CREATE_SEEN.fetch_add(1, Relaxed);
    tracing::debug!(
        n,
        args = format_args!("{a:x?}"),
        "companion: recorded CREATE_ANIM_SCENE (hash, flags, list, b, b)"
    );
}

/// `TASK_ENTER_ANIM_SCENE` as the game's scripts call it: the ped and the 0x48 bytes its
/// third cell points at (the parameters).
#[cfg(feature = "diagnostics")]
unsafe extern "C" fn entered_scene(regs: *mut larp_loader::callhook::Regs) {
    if ENTER_SEEN.load(Relaxed) >= RECORD || BUSY.load(Relaxed) {
        return;
    }
    // SAFETY: the hook's registers.
    let Some(a) = (unsafe { record_args(regs, 3) }) else {
        return;
    };
    let n = ENTER_SEEN.fetch_add(1, Relaxed);
    let block = super::game::read(a[2] as usize, 0x48).unwrap_or_default();
    let words: Vec<String> = block
        .chunks(8)
        .map(|c| format!("{:x}", u64::from_le_bytes(c.try_into().unwrap_or_default())))
        .collect();
    tracing::debug!(
        n,
        args = format_args!("{a:x?}"),
        block = words.join(" "),
        "companion: recorded TASK_ENTER_ANIM_SCENE (ped, ped, params)"
    );
}

/// Hooks the two natives to record the game's own calls.
///
/// # Safety
/// As [`install`].
#[cfg(feature = "diagnostics")]
unsafe fn install_recorder(base: usize) {
    // push rsi ; push rdi ; push rbx ; sub rsp, 40h
    const CREATE: [u8; 7] = [0x56, 0x57, 0x53, 0x48, 0x83, 0xec, 0x40];
    // push rsi ; sub rsp, 40h
    const ENTER: [u8; 5] = [0x56, 0x48, 0x83, 0xec, 0x40];
    // SAFETY: as the caller says; the prologues are compared by hook_entry.
    let c = unsafe {
        larp_loader::callhook::hook_entry(base + CREATE_ANIM_SCENE.at, &CREATE, created_scene)
    };
    // SAFETY: as above.
    let e = unsafe {
        larp_loader::callhook::hook_entry(base + TASK_ENTER_ANIM_SCENE.at, &ENTER, entered_scene)
    };
    // push rsi ; push rdi ; sub rsp, 58h / 68h
    const IN_PLACE: [u8; 6] = [0x56, 0x57, 0x48, 0x83, 0xec, 0x58];
    const NEAREST: [u8; 6] = [0x56, 0x57, 0x48, 0x83, 0xec, 0x68];
    // SAFETY: as above.
    let p = unsafe {
        larp_loader::callhook::hook_entry(
            base + TASK_START_SCENARIO_IN_PLACE_HASH.at,
            &IN_PLACE,
            started_scenario,
        )
    };
    // SAFETY: as above.
    let q = unsafe {
        larp_loader::callhook::hook_entry(
            base + TASK_USE_NEAREST_SCENARIO_TO_COORD.at,
            &NEAREST,
            nearest_scenario,
        )
    };
    tracing::debug!(
        in_place = ?p.err().map(|e| e.to_string()),
        nearest = ?q.err().map(|e| e.to_string()),
        "companion: scenario recorder (None: hooked)"
    );
    tracing::debug!(
        create = ?c.err().map(|e| e.to_string()),
        enter = ?e.err().map(|e| e.to_string()),
        "companion: anim scene recorder (None: hooked)"
    );
}

// ---------------------------------------------------------------- requests

/// What the keys ask.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Ask {
    /// Recruit the one aimed at, or let the companion go if aimed at them (or at nobody).
    Recruit,
    /// Wait here / follow again.
    Wait,
    /// Do the menu's item chosen.
    Play,
    /// The next companion becomes the current one.
    NextCompanion,
    /// The player to the map's waypoint.
    Teleport,
    /// This weather (by its name's joaat) set now and kept; `None`: the game's own again.
    Weather(Option<u32>),
}

/// The weather types of the game's main list (Kerosene's `weather_types.inc`, group 0, from
/// `data/levels/americas/weather.xml`): the name `SET_WEATHER_TYPE` hashes, and how the trainer
/// shows it.
pub const WEATHERS: &[(&str, &str)] = &[
    ("am_highpressure", "Alta pressão"),
    ("am_highpressure_cool", "Alta pressão fria"),
    ("am_clear", "Céu limpo"),
    ("am_clear_cool", "Limpo e fresco"),
    ("am_sunny", "Ensolarado"),
    ("am_scattered_clouds", "Nuvens esparsas"),
    ("am_clouds", "Nublado"),
    ("am_mixed", "Nuvens mistas"),
    ("am_mixed_heavy", "Muitas nuvens"),
    ("am_overcast_light", "Encoberto leve"),
    ("am_overcast_bright", "Encoberto claro"),
    ("am_overcast", "Encoberto"),
    ("am_haze", "Mormaço"),
    ("am_haze_cool", "Mormaço fresco"),
    ("am_veryhaze", "Mormaço forte"),
    ("am_misty", "Névoa"),
    ("am_patchymist", "Névoa esparsa"),
    ("am_fog", "Neblina"),
    ("am_veryfoggy", "Neblina densa"),
    ("am_seafog", "Neblina do mar"),
    ("am_drizzle", "Garoa"),
    ("am_shower", "Pancadas"),
    ("am_heavyshowera", "Pancadas fortes"),
    ("am_heavyshowerb", "Pancadas fortes 2"),
    ("am_rain", "Chuva"),
    ("am_heavyrain", "Chuva forte"),
    ("am_convection", "Formando tempestade"),
    ("am_thunder", "Trovoada"),
    ("am_thunder_lightning", "Trovões e raios"),
    ("am_thunder_storm", "Tempestade"),
    ("am_tropical_storm", "Tempest. tropical"),
    ("am_hurricane", "Furacão"),
    ("sandstorm", "Tempest. de areia"),
];

/// The weather the trainer set (its joaat; 0: the game's own).
static WEATHER: std::sync::atomic::AtomicU32 = std::sync::atomic::AtomicU32::new(0);

/// The weather of [`WEATHERS`] the trainer keeps (its index), if any.
pub fn weather_chosen() -> Option<usize> {
    let h = WEATHER.load(Relaxed);
    (h != 0)
        .then(|| WEATHERS.iter().position(|(id, _)| joaat(id) == h))
        .flatten()
}

/// Sets weather `index` of [`WEATHERS`] now and keeps it; `None`: back to the game's weather.
pub fn set_weather(index: Option<usize>) {
    if !READY.load(Relaxed) {
        super::game::say_pub("Clima indisponível (os natives do jogo não conferem).", false);
        return;
    }
    let hash = index.and_then(|i| WEATHERS.get(i)).map(|(id, _)| joaat(id));
    WEATHER.store(hash.unwrap_or(0), Relaxed);
    let mut q = ASKED.lock().unwrap_or_else(|e| e.into_inner());
    q.retain(|a| !matches!(a, Ask::Weather(_)));
    q.push(Ask::Weather(hash));
    ACTIVE.store(true, Relaxed);
}

static ASKED: Mutex<Vec<Ask>> = Mutex::new(Vec::new());
/// Whether the tick has work: something asked, or a companion to keep.
static ACTIVE: AtomicBool = AtomicBool::new(false);
static HAS_COMPANION: AtomicBool = AtomicBool::new(false);
/// How many companions there are (for the menu).
static COMPANIONS: AtomicUsize = AtomicUsize::new(0);

fn ask(a: Ask) {
    if !READY.load(Relaxed) {
        super::game::say_pub(
            "Companheira indisponível (veja no log as linhas \"companion\").",
            false,
        );
        return;
    }
    let mut q = ASKED.lock().unwrap_or_else(|e| e.into_inner());
    if q.len() < 4 {
        q.push(a);
    }
    ACTIVE.store(true, Relaxed);
}

/// What [`input`] took from the title this time.
pub struct Taken {
    /// Pad buttons not to give the title.
    pub pad: u32,
    /// Whether the menu has the arrows, Enter, Escape and Backspace.
    pub keys: bool,
}

/// The keys and pads (`pad`: the pads' buttons as `gameinput` names them), at each poll:
/// LT + d-pad up (F2) recruits or lets go; LT + d-pad left (Shift+F2) does the item chosen, or
/// stops it; LT + d-pad right wait / follow; LT + d-pad down opens the menu. In the menu: d-pad or arrows up and down move, A, d-pad right
/// or Enter choose, B, d-pad left, Escape or Backspace leave.
pub fn input(keys: &[u8], pad: u32, left_trigger: bool) -> Taken {
    const A: u32 = 0x4;
    const B_: u32 = 0x8;
    const UP: u32 = 0x40;
    const DOWN: u32 = 0x80;
    const LEFT: u32 = 0x100;
    const RIGHT: u32 = 0x200;
    const DPAD: u32 = UP | DOWN | LEFT | RIGHT;
    static WAS: AtomicU64 = AtomicU64::new(0);
    let now_ms = millis();
    let key = |k: u8| keys.contains(&k);
    let shift = key(0x10) || key(0xa0) || key(0xa1);
    let lt = left_trigger;
    let bits = [
        // 0 recruit, 1 do / stop, 2 wait / follow, 3 menu
        (lt && pad & UP != 0) || (key(0x71) && !shift),
        (lt && pad & LEFT != 0) || (key(0x71) && shift),
        lt && pad & RIGHT != 0,
        // (No F4 on the keyboard: Alt+F4, closing the window, opened the menu as the game ended and crashed it.)
        lt && pad & DOWN != 0,
        // 4 up, 5 down, 6 choose, 7 leave (the menu's)
        pad & UP != 0 || key(0x26),
        pad & DOWN != 0 || key(0x28),
        pad & (A | RIGHT) != 0 || key(0x0d) || key(0x27),
        pad & (B_ | LEFT) != 0 || key(0x1b) || key(0x08) || key(0x25),
        // 8 teleport to the map's waypoint (F8; Shift+F8 is the vehicle camera's)
        key(0x77) && !shift,
    ];
    let now: u64 = bits
        .iter()
        .enumerate()
        .fold(0, |n, (i, on)| n | (u64::from(*on) << i));
    let was = WAS.swap(now, Relaxed);
    let pressed = now & !was;
    let hit = |i: u32| pressed & (1 << i) != 0;

    let note_until = NOTE_UNTIL.load(Relaxed);
    if note_until != 0 && now_ms >= note_until && !MENU_OPEN.load(Relaxed) {
        NOTE_UNTIL.store(0, Relaxed);
        larp_gpu::overlay::hide_note();
    }

    if MENU_OPEN.load(Relaxed) {
        if hit(4) {
            menu_move(-1);
        } else if hit(5) {
            menu_move(1);
        } else if hit(6) {
            menu_choose();
        } else if hit(7) {
            menu_back();
        } else if hit(3) {
            MENU_OPEN.store(false, Relaxed);
            larp_gpu::overlay::hide_note();
        }
        return Taken {
            pad: DPAD | A | B_,
            keys: true,
        };
    }

    if hit(0) {
        ask(Ask::Recruit);
    }
    if hit(1) {
        ask(Ask::Play);
    }
    if hit(2) {
        ask(Ask::Wait);
    }
    if hit(3) {
        open_menu();
    }
    if hit(8) {
        ask(Ask::Teleport);
    }
    Taken {
        pad: if lt && pad & DPAD != 0 { DPAD } else { 0 },
        keys: false,
    }
}

// ---------------------------------------------------------------- the hook

/// The script thread our tick runs on (-1: none chosen yet), when it was last seen (ms), and
/// the election: candidates with how often each was sampled.
static CHOSEN: AtomicI64 = AtomicI64::new(-1);
static CHOSEN_SEEN: AtomicU64 = AtomicU64::new(0);
static ELECTION: Mutex<(u64, Vec<(i64, u32)>)> = Mutex::new((0, Vec::new()));
static LAST_TICK: AtomicU64 = AtomicU64::new(0);
static BUSY: AtomicBool = AtomicBool::new(false);

fn millis() -> u64 {
    static START: std::sync::OnceLock<std::time::Instant> = std::sync::OnceLock::new();
    START
        .get_or_init(std::time::Instant::now)
        .elapsed()
        .as_millis() as u64
        + 1
}

/// `PLAYER_PED_ID`'s handler was entered: only an atomic load unless there is work.
unsafe extern "C" fn entered(regs: *mut larp_loader::callhook::Regs) {
    // With nothing to do the tick still runs once a second (the vehicle the player is in is
    // mapped, a chosen weather kept).
    let gap = if ACTIVE.load(Relaxed) {
        TICK.as_millis() as u64
    } else {
        IDLE_TICK
    };
    if millis().saturating_sub(LAST_TICK.load(Relaxed)) < gap {
        return;
    }
    // SAFETY: the hook's saved registers; rcx is the handler's context.
    let ctx = unsafe { (*regs).rcx } as *const Ctx;
    // SAFETY: the context the VM passed (argc < 0: asked for its id, not a call).
    if ctx.is_null() || unsafe { (*ctx).argc } < 0 {
        return;
    }
    // Nothing is called while the game is paused (its menu, the map): what the tick does waits.
    if paused() {
        return;
    }
    if BUSY.swap(true, Relaxed) {
        return;
    }
    TICK_START.store(millis(), Relaxed);
    // (A panic must not unwind into the game's code.)
    let _ = std::panic::catch_unwind(|| {
        let thread = call(GET_ID_OF_THIS_THREAD, &[], 1)[0] as u32 as i32 as i64;
        if thread > 0 && elected(thread) {
            LAST_TICK.store(millis(), Relaxed);
            tick();
        }
    });
    CALLING.store(0, Relaxed);
    BUSY.store(false, Relaxed);
}

// ---------------------------------------------------------------- pause and watch

/// The bytes `_GET_PAUSE_STATE_FLAGS` (`+0x3eb0870`) puts together, each through a getter of its
/// own: `[+0x7446278]` (`+0x4f7b6a0`, `cmp byte [rip+d], 0`), `[+0xabbe2e0]` (`+0x523c900`,
/// `mov al, [rip+d]`) and `[+0xabbe2e1]` (`+0x523c910`, `movzx eax, byte [rip+d]`). Any of them
/// set: the game is paused. Each getter's code is compared and its address taken from it.
const PAUSE_GETTERS: [(usize, &[u8], usize, usize); 3] = [
    (0x04F7_B6A0, &[0x80, 0x3d], 7, 0x0744_6278),
    (0x0523_C900, &[0x8a, 0x05], 6, 0x0ABB_E2E0),
    (0x0523_C910, &[0x0f, 0xb6, 0x05], 7, 0x0ABB_E2E1),
];

/// The pause bytes' addresses (0: not found; then the game is never taken as paused).
static PAUSE_AT: [AtomicUsize; 3] = [AtomicUsize::new(0), AtomicUsize::new(0), AtomicUsize::new(0)];

fn find_pause(base: usize) {
    let mut found = 0;
    for (i, &(at, op, len, want)) in PAUSE_GETTERS.iter().enumerate() {
        let Some(code) = read(base + at, len) else {
            continue;
        };
        if !code.starts_with(op) {
            continue;
        }
        let d = op.len();
        let Ok(disp) = code[d..d + 4].try_into().map(i32::from_le_bytes) else {
            continue;
        };
        let target = (at + len).wrapping_add_signed(disp as isize);
        if target == want {
            PAUSE_AT[i].store(base + target, Relaxed);
            found += 1;
        }
    }
    tracing::info!(found, "companion: the game's pause bytes (of 3; the tick waits while any is set)");
}

/// Whether the game is paused (its pause menu, the map), from its own bytes.
fn paused() -> bool {
    PAUSE_AT.iter().any(|a| {
        let at = a.load(Relaxed);
        // SAFETY: a byte of the title image's data, found from the code that reads it.
        at != 0 && unsafe { (at as *const u8).read_volatile() } != 0
    })
}

/// When the running tick started.
static TICK_START: AtomicU64 = AtomicU64::new(0);
/// The native being called (an index into [`ALL`] plus one; 0: none).
static CALLING: AtomicUsize = AtomicUsize::new(0);

/// Once a second: a tick running for more than 5 s is told to the log once, with the native it
/// is in (the game froze there).
fn watch() {
    let mut told = 0;
    loop {
        std::thread::sleep(Duration::from_secs(1));
        if !BUSY.load(Relaxed) {
            continue;
        }
        let start = TICK_START.load(Relaxed);
        if start == told || millis().saturating_sub(start) < 5_000 {
            continue;
        }
        told = start;
        let n = CALLING.load(Relaxed);
        tracing::error!(
            native = n.checked_sub(1).and_then(|i| ALL.get(i)).map_or("(none)", |n| n.name),
            seconds = millis().saturating_sub(start) / 1000,
            paused = paused(),
            "companion: the tick has not come back (the game is stuck in it)"
        );
    }
}

/// Whether the tick runs on `thread` now: the script thread sampled most over the first second
/// of work, kept while it keeps calling (another is chosen after 3 s without it).
fn elected(thread: i64) -> bool {
    let now = millis();
    let chosen = CHOSEN.load(Relaxed);
    if chosen >= 0 {
        if thread == chosen {
            CHOSEN_SEEN.store(now, Relaxed);
            return true;
        }
        if now.saturating_sub(CHOSEN_SEEN.load(Relaxed)) < 3_000 {
            return false;
        }
        tracing::debug!(chosen, "companion: script thread stopped; choosing another");
        CHOSEN.store(-1, Relaxed);
    }
    let mut e = ELECTION.lock().unwrap_or_else(|e| e.into_inner());
    if e.0 == 0 {
        *e = (now, Vec::new());
    }
    match e.1.iter_mut().find(|c| c.0 == thread) {
        Some(c) => c.1 += 1,
        None => e.1.push((thread, 1)),
    }
    if now.saturating_sub(e.0) < 1_000 {
        // One sample per tick's time: the threads that call most are sampled most.
        LAST_TICK.store(now, Relaxed);
        return false;
    }
    let best = e.1.iter().max_by_key(|c| c.1).map_or(thread, |c| c.0);
    tracing::debug!(best, candidates = ?e.1, "companion: runs on game script thread");
    *e = (0, Vec::new());
    CHOSEN.store(best, Relaxed);
    CHOSEN_SEEN.store(now, Relaxed);
    best == thread
}

// ---------------------------------------------------------------- the tick

/// What plays: an animation being set up or tried.
#[derive(Clone, Copy, Debug)]
struct Anim {
    /// When it began (or its task was given).
    since: u64,
    act: Act,
    /// The scenario's hash (scenarios).
    hash: u32,
    /// Whether the scenario task was given (after its assets loaded).
    started: bool,
}

struct State {
    /// The current companion: the one the actions are for.
    companion: Ent,
    /// The other companions (following too).
    extra: Vec<Ent>,
    group: Ent,
    waiting: bool,
    /// Whether the group took the companion (else a follow task leads them).
    in_group: bool,
    last_check: u64,
    anim: Option<Anim>,
    /// The companions doing a menu item (out of the group's lead; `keep` leaves them be).
    acted: Vec<Ent>,
    /// The player does a menu item too.
    me_acting: bool,
    /// A ped just made: when, and where (the place's two cells).
    making: Option<(u64, u64, u64)>,
    /// Until when the companions fight for the player (`keep` does not pull them back).
    fighting_until: u64,
    /// Companions told to wait one by one (LT+→ aimed at them).
    held: Vec<Ent>,
    /// Companions the group did not take (a follow task leads them; `keep` does not retry).
    loose: Vec<Ent>,
    /// The vehicle the player is in (the companions are told to get in), and when they were
    /// last told.
    ride: Option<(Ent, u64)>,
    /// A copy of a ped being made (the game's async create).
    copying: Option<Copying>,
}

impl State {
    /// Every companion, the current one first.
    fn all(&self) -> Vec<Ent> {
        std::iter::once(self.companion)
            .filter(|t| t.some())
            .chain(self.extra.iter().copied())
            .collect()
    }
}

static STATE: Mutex<State> = Mutex::new(State {
    companion: Ent([0, 0]),
    extra: Vec::new(),
    group: Ent([0, 0]),
    waiting: false,
    in_group: false,
    last_check: 0,
    anim: None,
    acted: Vec::new(),
    me_acting: false,
    making: None,
    fighting_until: 0,
    held: Vec::new(),
    loose: Vec::new(),
    ride: None,
    copying: None,
});

fn say(text: &str, ok: bool) {
    super::game::say_pub(text, ok);
    note(text);
}

fn tick() {
    let asked: Vec<Ask> = std::mem::take(&mut *ASKED.lock().unwrap_or_else(|e| e.into_inner()));
    let mut s = STATE.lock().unwrap_or_else(|e| e.into_inner());
    let me = ent(PLAYER_PED_ID, &[]);
    if !me.some() {
        return;
    }
    for a in asked {
        match a {
            Ask::Recruit => recruit_or_dismiss(&mut s, me),
            Ask::Wait => wait_or_follow(&mut s, me),
            Ask::Play => start_anim(&mut s, me),
            Ask::Teleport => teleport(me),
            Ask::NextCompanion => {
                next_companion(&mut s);
                say(
                    &format!("Companheira atual trocada (de {}).", s.all().len()),
                    true,
                );
            }
            Ask::Weather(w) => weather(w),
        }
    }
    keep(&mut s, me);
    ride(&mut s, me);
    defend(&mut s, me);
    clothes_tick();
    late(&mut s, me);
    find_made(&mut s, me);
    copy_tick(&mut s, me);
    weather_keep();
    load_tick();
    settle_tick(me);
    map_vehicle(me);
    if s.anim.is_some() {
        anim_step(&mut s, me);
    }
    let has = s.companion.some();
    HAS_COMPANION.store(has, Relaxed);
    let more = !ASKED.lock().unwrap_or_else(|e| e.into_inner()).is_empty();
    ACTIVE.store(
        has || more || s.anim.is_some() || s.making.is_some() || s.copying.is_some()
            || settling()
            || loading(),
        Relaxed,
    );
}

// ---------------------------------------------------------------- weather

/// What the weather was asked to be and what the game took: the joaat asked, the type the
/// game reports for it, the game's own weather from before (to hand back), when it was last
/// checked and how often it was set again.
struct Weather {
    asked: u32,
    seen: u32,
    before: u32,
    checked: u64,
    again: u32,
}

static WEATHER_STATE: Mutex<Weather> = Mutex::new(Weather {
    asked: 0,
    seen: 0,
    before: 0,
    checked: 0,
    again: 0,
});

/// `SET_WEATHER_TYPE(hash, now, persist, over time, seconds, flags, ?)` as Kerosene read its
/// handler: now and persistent sets both the previous and the next weather to it and stops the
/// cycle; flags 2 switches the clouds at once too. (Now but not persistent only jumps to where
/// it sits in the cycle, and the cycle carries on: why a weather "doesn't stay".)
fn force_weather(hash: u32, persist: bool) {
    call(
        SET_WEATHER_TYPE,
        &[
            I(i64::from(hash)),
            B(true),
            B(persist),
            B(false),
            F(0.0),
            I(if persist { 2 } else { 0 }),
            I(0),
        ],
        0,
    );
}

fn next_weather() -> u32 {
    call(GET_NEXT_WEATHER_TYPE_HASH_NAME, &[], 1)[0] as u32
}

fn weather_label(hash: u32) -> &'static str {
    WEATHERS
        .iter()
        .find(|(id, _)| joaat(id) == hash)
        .map_or("?", |(_, l)| l)
}

/// Sets weather `hash` now and keeps it, or (`None`) gives the weather back to the game's cycle.
fn weather(hash: Option<u32>) {
    let mut w = WEATHER_STATE.lock().unwrap_or_else(|e| e.into_inner());
    let Some(hash) = hash else {
        call(CLEAR_OVERRIDE_WEATHER, &[], 0);
        call(CLEAR_WEATHER_TYPE_PERSIST, &[], 0);
        // The weather from before, the cycle's way (not persistent), ends the forced one.
        let back = if w.before != 0 { w.before } else { next_weather() };
        if back != 0 {
            force_weather(back, false);
        }
        tracing::debug!(back = format_args!("{back:08x}"), "companion: weather back to the game");
        *w = Weather {
            asked: 0,
            seen: 0,
            before: 0,
            checked: 0,
            again: 0,
        };
        say("Clima de volta ao normal do jogo.", true);
        return;
    };
    let was = next_weather();
    if w.asked == 0 {
        w.before = was;
    }
    force_weather(hash, true);
    let (prev, next) = (
        call(GET_PREV_WEATHER_TYPE_HASH_NAME, &[], 1)[0] as u32,
        next_weather(),
    );
    tracing::debug!(
        asked = format_args!("{hash:08x}"),
        was = format_args!("{was:08x}"),
        prev = format_args!("{prev:08x}"),
        next = format_args!("{next:08x}"),
        "companion: weather set"
    );
    w.asked = hash;
    w.seen = next;
    w.checked = millis();
    w.again = 0;
    if next == hash || next != was {
        say(&format!("Clima: {} (fixo).", weather_label(hash)), true);
    } else {
        say(
            &format!(
                "O jogo não aceitou o clima {} agora (missão ou cena pode estar no controle).",
                weather_label(hash)
            ),
            false,
        );
    }
}

/// A weather the trainer set, set again if the game (a script, the cycle) changed it: checked
/// every 3 s, at most 20 times in a row.
fn weather_keep() {
    let mut w = WEATHER_STATE.lock().unwrap_or_else(|e| e.into_inner());
    if w.asked == 0 || millis().saturating_sub(w.checked) < 3_000 {
        return;
    }
    w.checked = millis();
    let now = next_weather();
    if now == w.seen || now == w.asked {
        w.again = 0;
        return;
    }
    if w.again >= 20 {
        return;
    }
    w.again += 1;
    tracing::debug!(
        now = format_args!("{now:08x}"),
        kept = format_args!("{:08x}", w.asked),
        "companion: weather changed by the game; set again"
    );
    force_weather(w.asked, true);
    w.seen = next_weather();
}

// ---------------------------------------------------------------- vehicle models loaded first

/// A vehicle model being loaded for the trainer: which, and since when.
static LOADING: Mutex<Option<(u64, u64)>> = Mutex::new(None);
/// The models loaded and held (`REQUEST_MODEL` not given back), the latest last: the game's
/// spawner finds them there and does not wait. The oldest is given back past [`HELD`].
static LOADED: Mutex<Vec<u64>> = Mutex::new(Vec::new());
const HELD: usize = 4;
/// How long a model is waited for.
const LOAD_FOR: u64 = 20_000;

/// Whether the model `hash` is loaded and held (the game's spawner can be called with it).
pub fn model_ready(hash: u64) -> bool {
    LOADED
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .contains(&hash)
}

/// Has the model `hash` loaded (without waiting); the vehicle is asked of the game again when
/// it is there. False when the natives are not there to do it.
pub fn load_vehicle(hash: u64) -> bool {
    if !READY.load(Relaxed) {
        return false;
    }
    *LOADING.lock().unwrap_or_else(|e| e.into_inner()) = Some((hash, millis()));
    ACTIVE.store(true, Relaxed);
    true
}

fn loading() -> bool {
    LOADING.lock().unwrap_or_else(|e| e.into_inner()).is_some()
}

/// The model being loaded asked for again (the streamer keeps one request) until it is there;
/// then held, and the vehicle asked of the game.
fn load_tick() {
    let mut l = LOADING.lock().unwrap_or_else(|e| e.into_inner());
    let Some((model, since)) = *l else {
        return;
    };
    if yes(HAS_MODEL_LOADED, &[I(model as i64)]) {
        *l = None;
        drop(l);
        let mut held = LOADED.lock().unwrap_or_else(|e| e.into_inner());
        held.retain(|&m| m != model);
        held.push(model);
        while held.len() > HELD {
            let old = held.remove(0);
            call(SET_MODEL_AS_NO_LONGER_NEEDED, &[I(old as i64)], 0);
        }
        drop(held);
        tracing::info!(
            model = format_args!("{model:016x}"),
            ms = millis().saturating_sub(since),
            "companion: vehicle model loaded; asked of the game's spawner"
        );
        super::game::spawn_loaded(model);
        return;
    }
    if millis().saturating_sub(since) > LOAD_FOR {
        *l = None;
        call(SET_MODEL_AS_NO_LONGER_NEEDED, &[I(model as i64)], 0);
        tracing::info!(
            model = format_args!("{model:016x}"),
            "companion: vehicle model not loaded in time"
        );
        say(
            "O modelo não carregou a tempo (memória de streaming cheia?); tente de novo.",
            false,
        );
        return;
    }
    call(REQUEST_MODEL, &[I(model as i64)], 0);
}

// ---------------------------------------------------------------- vehicles the trainer made

/// A vehicle the game's spawner was asked for, to be put on the ground: its model and when.
struct Settle {
    model: u64,
    since: u64,
}

static SETTLE: Mutex<Option<Settle>> = Mutex::new(None);
/// The vehicles already put down (the latest few), not to be taken again for a new one of the
/// same model.
static SETTLED: Mutex<Vec<Ent>> = Mutex::new(Vec::new());
/// How long a vehicle asked for is looked for.
const SETTLE_FOR: u64 = 4_000;

/// The game's spawner (`trainer::game`) made a vehicle of model `model` in front of the player,
/// 2 m up with its physics asleep (it stays in the air until touched): the tick finds it and
/// puts it on the ground.
pub fn settle_vehicle(model: u64) {
    if !READY.load(Relaxed) {
        return;
    }
    *SETTLE.lock().unwrap_or_else(|e| e.into_inner()) = Some(Settle {
        model,
        since: millis(),
    });
    ACTIVE.store(true, Relaxed);
}

/// Whether a vehicle is still to be put down.
fn settling() -> bool {
    SETTLE.lock().unwrap_or_else(|e| e.into_inner()).is_some()
}

/// The vehicle asked for, looked for near where the spawner puts it (10 m in front of the
/// player, or beside, where there is room) until it is there; then put on the ground and its
/// physics woken.
fn settle_tick(me: Ent) {
    let mut pending = SETTLE.lock().unwrap_or_else(|e| e.into_inner());
    let Some(want) = pending.as_ref() else {
        return;
    };
    if millis().saturating_sub(want.since) > SETTLE_FOR {
        tracing::info!(
            model = format_args!("{:016x}", want.model),
            "companion: the vehicle made was not found to put on the ground"
        );
        *pending = None;
        return;
    }
    let model = want.model;
    let r = call(
        GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS,
        &[E(me), V(0.0, 10.0, 0.0)],
        2,
    );
    let (x, y, z) = (
        f32::from_bits(r[0] as u32),
        f32::from_bits((r[0] >> 32) as u32),
        f32::from_bits(r[1] as u32),
    );
    let mine = ent(GET_VEHICLE_PED_IS_USING, &[E(me), B(false)]);
    let mut settled = SETTLED.lock().unwrap_or_else(|e| e.into_inner());
    let mut found = None;
    // Its flags' meaning is not known; with the model, then any vehicle of that model.
    'look: for (m, flags) in [(model, 0i64), (model, 70), (0, 0), (0, 70)] {
        let v = ent(
            GET_CLOSEST_VEHICLE,
            &[V(x, y, z), F(14.0), I(m as i64), I(flags)],
        );
        if !v.some() || v == mine || settled.contains(&v) || !yes(DOES_ENTITY_EXIST, &[E(v)]) {
            continue;
        }
        if call(GET_ENTITY_MODEL, &[E(v)], 1)[0] != model {
            continue;
        }
        found = Some(v);
        break 'look;
    }
    let Some(v) = found else {
        return;
    };
    *pending = None;
    let before = coords(v);
    let on = yes(
        SET_VEHICLE_ON_GROUND_PROPERLY,
        &[E(v), B(false), I(0), B(false)],
    );
    let placed = on || yes(PLACE_ENTITY_ON_GROUND_PROPERLY, &[E(v), B(false)]);
    call(ACTIVATE_PHYSICS, &[E(v)], 0);
    tracing::info!(
        model = format_args!("{model:016x}"),
        ?before,
        after = ?coords(v),
        on,
        placed,
        "companion: vehicle made put on the ground"
    );
    settled.push(v);
    if settled.len() > 8 {
        settled.remove(0);
    }
}

// ---------------------------------------------------------------- vehicles the player was in

/// The vehicle the player was last seen in (mapped once each time they get in).
static LAST_VEHICLE: Mutex<Ent> = Mutex::new(Ent([0, 0]));
static NEXT_VEHICLE_LOOK: AtomicU64 = AtomicU64::new(0);

/// Once a second: the vehicle the player is in, kept by [`super::garage`] (model and class),
/// told the first time a model is kept.
fn map_vehicle(me: Ent) {
    if millis() < NEXT_VEHICLE_LOOK.load(Relaxed) {
        return;
    }
    NEXT_VEHICLE_LOOK.store(millis() + 1_000, Relaxed);
    let v = ent(GET_VEHICLE_PED_IS_USING, &[E(me), B(false)]);
    let mut last = LAST_VEHICLE.lock().unwrap_or_else(|e| e.into_inner());
    if !v.some() || !yes(DOES_ENTITY_EXIST, &[E(v)]) {
        *last = Ent::default();
        return;
    }
    if *last == v {
        return;
    }
    *last = v;
    let key = call(GET_ENTITY_MODEL, &[E(v)], 1)[0];
    let class = call(GET_VEHICLE_CLASS, &[E(v)], 1)[0] as u32;
    tracing::debug!(
        key = format_args!("{key:016x}"),
        class,
        name = ?super::garage::display(key),
        "companion: player's vehicle"
    );
    if super::garage::remember(key, class) {
        let name = super::garage::display(key).unwrap_or_else(|| format!("modelo {key:016x}"));
        say(
            &format!(
                "Veículo mapeado: {name} ({}) — já dá para criar no F11.",
                super::garage::class_name(class)
            ),
            true,
        );
    }
}

/// The ped the player aims at: free aim (armed), lock-on, the interaction target (unarmed aim,
/// what "greet" acts on), the focus; else the ped closest to a point 2.5 m in front of the
/// player, within 3 m of it. Each answer goes to the log.
fn aimed(me: Ent) -> Option<Ent> {
    // The local player is player 0 (`PLAYER_ID`, as the databases name +0x22d3120, gives a
    // pointer, not the index these natives take: their `+0x4b0330(0)` is `[+0xab56e38]`).
    let player = 0i64;
    let mut seen = Vec::new();
    let mut found = None;
    for n in [
        GET_ENTITY_PLAYER_IS_FREE_AIMING_AT,
        GET_PLAYER_TARGET_ENTITY,
        GET_PLAYER_INTERACTION_TARGET_ENTITY,
        GET_PLAYER_CURRENT_FOCUS_ENTITY,
    ] {
        let mut out = Ent::default();
        let mut args = vec![I(player), P((&raw mut out).cast())];
        if n.id == GET_PLAYER_INTERACTION_TARGET_ENTITY.id {
            args.extend([B(false), B(false)]);
        }
        let hit = yes(n, &args);
        seen.push((n.name, hit, out.0));
        if hit && out.some() && out != me {
            found = Some(out);
            break;
        }
    }
    if found.is_none() {
        let r = call(
            GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS,
            &[E(me), V(0.0, 2.5, 0.0)],
            2,
        );
        let point = (
            f32::from_bits(r[0] as u32),
            f32::from_bits((r[0] >> 32) as u32),
            f32::from_bits(r[1] as u32),
        );
        tracing::debug!(?point, mine = ?coords(me), "companion: looking in front");
        // Its flags' meaning is not known: the likeliest first.
        for (a, b, rest) in [
            (true, true, false),
            (false, false, false),
            (true, true, true),
        ] {
            let mut out = Ent::default();
            let hit = yes(
                GET_CLOSEST_PED,
                &[
                    // The point's cells as they came.
                    I(r[0] as i64),
                    I(r[1] as i64),
                    F(3.0),
                    B(a),
                    B(b),
                    P((&raw mut out).cast()),
                    B(rest),
                    B(rest),
                    B(rest),
                    B(rest),
                ],
            );
            seen.push(("GET_CLOSEST_PED", hit, out.0));
            if hit && out.some() && out != me {
                found = Some(out);
                break;
            }
        }
    }
    tracing::debug!(player, ?me, ?seen, ?found, "companion: aim");
    found
}

fn recruit_or_dismiss(s: &mut State, me: Ent) {
    let target = aimed(me);
    let Some(t) = target else {
        say(
            "Mire em alguém (ou fique de frente, perto) e aperte LT + ↑ (F2).",
            false,
        );
        return;
    };
    if s.all().contains(&t) {
        dismiss_ped(s, t);
        say(
            &format!("Companheira dispensada (ficam {}).", s.all().len()),
            true,
        );
        return;
    }
    if t == me || !yes(IS_ENTITY_A_PED, &[E(t)]) {
        say("Isso não é uma pessoa.", false);
        return;
    }
    if yes(IS_PED_DEAD_OR_DYING, &[E(t), B(true)]) {
        say("Essa pessoa está morta.", false);
        return;
    }
    recruit(s, t, me);
}

/// Makes `t` a companion: the current one (the one the actions are for); the one before follows
/// on among the others.
fn recruit(s: &mut State, t: Ent, me: Ent) {
    call(SET_ENTITY_AS_MISSION_ENTITY, &[E(t), B(true), B(true)], 0);
    if s.companion.some() {
        let before = s.companion;
        s.extra.push(before);
    }
    s.companion = t;
    s.waiting = false;
    let member = join_ped(s, t, me);
    let human = yes(IS_PED_HUMAN, &[E(t)]);
    tracing::debug!(
        ?t,
        member,
        human,
        count = s.all().len(),
        "companion: recruited"
    );
    say(
        &format!(
            "Recrutada! Companheiras: {}. LT+↓ menu · LT+← fazer/parar · LT+→ esperar/seguir · LT+↑ nela: dispensar.",
            s.all().len()
        ),
        true,
    );
}

/// Puts `t` in the player's group (made if the player has none), friendly, able to fight; a
/// follow task if the group does not take them. Whether the group took them.
fn join_ped(s: &mut State, t: Ent, me: Ent) -> bool {
    let mut group = ent(GET_PED_GROUP_INDEX, &[E(me)]);
    if !group.some() || !yes(DOES_GROUP_EXIST, &[E(group)]) {
        // The group made before, if it is still there (a new one each time left the companions
        // in groups the player did not lead).
        if s.group.some() && yes(DOES_GROUP_EXIST, &[E(s.group)]) {
            group = s.group;
        } else {
            group = ent(CREATE_GROUP, &[I(0)]);
        }
        call(SET_PED_AS_GROUP_LEADER, &[E(me), E(group), B(false)], 0);
        let led = ent(GET_PED_GROUP_INDEX, &[E(me)]) == group;
        tracing::debug!(?group, led, "companion: the player leads a group");
    }
    s.group = group;
    call(SET_PED_AS_GROUP_MEMBER, &[E(t), E(group)], 0);
    if has_group_flags(t) {
        call(
            SET_PED_CAN_TELEPORT_TO_GROUP_LEADER,
            &[E(t), E(group), B(true)],
            0,
        );
    } else {
        tracing::debug!(?t, "companion: no group flags component; teleport to leader not set");
    }
    call(SET_GROUP_SEPARATION_RANGE, &[E(group), F(999.0)], 0);
    let rel = call(GET_PED_RELATIONSHIP_GROUP_HASH, &[E(me)], 1)[0] as u32;
    call(
        SET_PED_RELATIONSHIP_GROUP_HASH,
        &[E(t), I(i64::from(rel))],
        0,
    );
    call(SET_PED_COMBAT_ABILITY, &[E(t), I(2)], 0);
    // As in GTA V: 46 always fight, 5 fight armed peds when unarmed.
    for attr in [46, 5] {
        call(SET_PED_COMBAT_ATTRIBUTES, &[E(t), I(attr), B(true)], 0);
    }
    call(SET_PED_KEEP_TASK, &[E(t), B(true)], 0);
    let member = yes(IS_PED_GROUP_MEMBER, &[E(t), E(group), B(false)]);
    if t == s.companion {
        s.in_group = member;
    }
    s.loose.retain(|p| *p != t);
    if !member {
        s.loose.push(t);
    }
    if !member {
        follow_task(t, me);
    }
    member
}

/// The current companion back in the group.
fn join(s: &mut State, me: Ent) -> bool {
    let t = s.companion;
    join_ped(s, t, me)
}

fn follow_task(t: Ent, me: Ent) {
    call(
        TASK_FOLLOW_TO_OFFSET_OF_ENTITY,
        &[
            E(t),
            E(me),
            V(0.6, -1.2, 0.0),
            F(2.0),
            I(-1),
            F(1.5),
            B(true),
            B(true),
            B(true),
            B(false),
            B(false),
        ],
        0,
    );
}

/// Lets `t` go (the game's again); if they were the current companion, the last of the others
/// takes their place.
fn dismiss_ped(s: &mut State, t: Ent) {
    let mut p = t;
    if yes(DOES_ENTITY_EXIST, &[E(p)]) {
        call(REMOVE_PED_FROM_GROUP, &[E(p)], 0);
        call(CLEAR_PED_TASKS, &[E(p), B(false), B(false)], 0);
        call(SET_PED_KEEP_TASK, &[E(p), B(false)], 0);
        calm(p, false);
        call(SET_PED_AS_NO_LONGER_NEEDED, &[P((&raw mut p).cast())], 0);
    }
    forget(s, t);
}

/// Takes `t` off the lists (gone, dead or let go).
fn forget(s: &mut State, t: Ent) {
    s.held.retain(|p| *p != t);
    s.loose.retain(|p| *p != t);
    s.extra.retain(|p| *p != t);
    s.acted.retain(|p| *p != t);
    if s.companion == t {
        s.companion = s.extra.pop().unwrap_or_default();
        s.anim = None;
        if !s.companion.some() {
            s.waiting = false;
        }
    }
}

/// Makes the next companion the current one.
fn next_companion(s: &mut State) {
    if s.extra.is_empty() {
        return;
    }
    let before = s.companion;
    s.companion = s.extra.remove(0);
    if before.some() {
        s.extra.push(before);
    }
}

/// The companion the player aims at (or faces, near), if it is one.
fn aimed_companion(s: &State, me: Ent) -> Option<Ent> {
    aimed(me).filter(|t| s.all().contains(t))
}

/// LT+→: aimed at a companion, that one waits or follows; else all of them.
fn wait_or_follow(s: &mut State, me: Ent) {
    let all = s.all();
    if all.is_empty() {
        say(
            "Você não tem companheira (mire em alguém e aperte LT + ↑).",
            false,
        );
        return;
    }
    if let Some(t) = aimed_companion(s, me) {
        if s.waiting || s.held.contains(&t) {
            s.held.retain(|p| *p != t);
            if s.waiting {
                // The others keep waiting.
                s.waiting = false;
                s.held.extend(all.iter().copied().filter(|p| *p != t));
            }
            call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
            join_ped(s, t, me);
            say("Essa volta a seguir você.", true);
        } else {
            s.held.push(t);
            hold(t);
            say(
                "Essa espera aqui (mire nela e LT + → de novo: seguir).",
                true,
            );
        }
        return;
    }
    if s.waiting || !s.held.is_empty() {
        s.waiting = false;
        s.held.clear();
        for t in all {
            call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
            join_ped(s, t, me);
        }
        say("Todas voltam a seguir você.", true);
    } else {
        s.waiting = true;
        for t in all {
            hold(t);
        }
        say(
            "Todas esperam aqui (LT + → de novo: seguir; mirando numa: só ela).",
            true,
        );
    }
}

fn hold(t: Ent) {
    call(REMOVE_PED_FROM_GROUP, &[E(t)], 0);
    call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
    call(TASK_STAND_STILL, &[E(t), I(-1)], 0);
}

/// Every 0.5 s: when the player gets in a vehicle, the companions that follow (not waiting, not
/// doing something) are told to get in too, each to a free seat (again every 6 s while not in);
/// when the player gets out, they get out and follow again. The group does this on its own when
/// it works; this is for when it does not.
fn ride(s: &mut State, me: Ent) {
    static LAST: AtomicU64 = AtomicU64::new(0);
    if s.all().is_empty() || millis().saturating_sub(LAST.load(Relaxed)) < 500 {
        return;
    }
    LAST.store(millis(), Relaxed);
    let veh = ent(GET_VEHICLE_PED_IS_USING, &[E(me), B(false)]);
    let followers: Vec<Ent> = s
        .all()
        .into_iter()
        .filter(|t| !s.waiting && !s.held.contains(t) && !s.acted.contains(t))
        .collect();
    if !veh.some() {
        if let Some((was, _)) = s.ride.take() {
            for t in followers {
                if yes(IS_PED_IN_VEHICLE, &[E(t), E(was), B(false)]) {
                    call(TASK_LEAVE_ANY_VEHICLE, &[E(t), I(0), I(0)], 0);
                }
                join_ped(s, t, me);
            }
            tracing::debug!("companion: the player got out; the companions follow");
        }
        return;
    }
    let since = match s.ride {
        Some((v, at)) if v == veh => at,
        _ => {
            // Let the group seat them first.
            s.ride = Some((veh, millis() + 2_500));
            tracing::debug!(?veh, "companion: the player is in a vehicle");
            return;
        }
    };
    if millis() < since {
        return;
    }
    s.ride = Some((veh, millis() + 6_000));
    let seats = call(GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS, &[E(veh)], 1)[0] as i64;
    let mut seat = 0;
    for t in followers {
        if yes(IS_PED_IN_VEHICLE, &[E(t), E(veh), B(false)])
            || ent(GET_VEHICLE_PED_IS_ENTERING, &[E(t), B(false)]) == veh
        {
            continue;
        }
        while seat < seats.min(8) && !yes(IS_VEHICLE_SEAT_FREE, &[E(veh), I(seat), B(false)]) {
            seat += 1;
        }
        if seat >= seats.min(8) {
            tracing::debug!(?t, seats, "companion: no free seat");
            break;
        }
        call(
            TASK_ENTER_VEHICLE,
            &[E(t), E(veh), I(20_000), I(seat), F(2.0), I(1)],
            0,
        );
        tracing::debug!(?t, seat, "companion: told to get in");
        seat += 1;
    }
}

/// Every 2 s: the companions still there and alive, still in the group (unless waiting or
/// doing something).
fn keep(s: &mut State, me: Ent) {
    if s.all().is_empty() || millis().saturating_sub(s.last_check) < 2_000 {
        return;
    }
    s.last_check = millis();
    for t in s.all() {
        if !yes(DOES_ENTITY_EXIST, &[E(t)]) {
            forget(s, t);
            say("Uma companheira sumiu.", false);
            continue;
        }
        if yes(IS_PED_DEAD_OR_DYING, &[E(t), B(true)]) {
            dismiss_ped(s, t);
            say("Uma companheira morreu.", false);
            continue;
        }
        if !s.waiting
            && !s.held.contains(&t)
            && !s.loose.contains(&t)
            && s.ride.is_none()
            && millis() >= s.fighting_until
            && !s.acted.contains(&t)
            && (t != s.companion || (s.anim.is_none() && LATE_REJOIN.load(Relaxed) == 0))
            && s.group.some()
            && !yes(IS_PED_GROUP_MEMBER, &[E(t), E(s.group), B(false)])
        {
            tracing::debug!(?t, "companion: left the group; joining again");
            join_ped(s, t, me);
        }
    }
}

/// When someone hurts the player (a blow or a shot), every companion fights them.
fn defend(s: &mut State, me: Ent) {
    let all = s.all();
    if all.is_empty() || !yes(HAS_ENTITY_BEEN_DAMAGED_BY_ANY_PED, &[E(me)]) {
        return;
    }
    let by = ent(GET_ENTITY_MOST_RECENT_DAMAGER, &[E(me)]);
    call(CLEAR_ENTITY_LAST_DAMAGE_ENTITY, &[E(me)], 0);
    if !by.some()
        || by == me
        || all.contains(&by)
        || !yes(IS_ENTITY_A_PED, &[E(by)])
        || yes(IS_PED_DEAD_OR_DYING, &[E(by), B(true)])
    {
        tracing::debug!(?by, "companion: player hurt; no one to fight");
        return;
    }
    let fresh = millis() >= s.fighting_until;
    s.fighting_until = millis() + 20_000;
    for t in all {
        if s.acted.contains(&t) {
            continue;
        }
        call(TASK_COMBAT_PED, &[E(t), E(by), I(0), I(16), I(0), I(0)], 0);
    }
    tracing::debug!(?by, "companion: defending the player");
    if fresh {
        say("Atacaram você: as companheiras vão defender!", true);
    }
}

// ---------------------------------------------------------------- clothes
//
// A ped's look is a list of MetaPed components, each in a category (hats, tshirts, basetops...);
// the outfit collections don't take any off a live ped (tried in game: the game says yes, nothing
// changes). The game's own removal routine does, as Kerosene found and uses on 1.0.2.1
// (github.com/ACDevkit/Kerosene, src/metaped.cpp), checked here against the same executable:
//   0x0526E340  CPed* from the 16-byte entity reference (the ped natives' resolver)
//   0x00FE83B0  MetaPed object from the ped's ECS handle (CPed +0x9C); its components: count
//               +0x160, blocks of 3 at +0x168 + (i / 3) * 8, entry (i % 3) * 0x28, entry +0 the
//               component's definition, definition +0x54 its category (joaat of its name)
//   0x027AB720  (CPed*, &{u32* categories; u32 count; u32 0}, null, flags 0x1D): takes every
//               component in those categories off and queues the rebuild (the game's own
//               _REMOVE_PED_RESTRICTED_OUTFIT_ITEMS calls it with six of its own).
// The body is two layers under the clothes (basetops + basebottoms, or bodyuppers + bodylowers on
// story models): clothes come off only a ped that has both, else only its accessories (a ped
// without them wears its skin in its clothes). Hair, face, eyes, teeth stay.

const RESOLVE_AT: usize = 0x0526_E340;
const META_AT: usize = 0x00FE_83B0;
const STRIP_AT: usize = 0x027A_B720;
/// Their first bytes in 1.0.2.1: a moved or patched routine is never called.
const RESOLVE_SIG: [u8; 6] = [0x56, 0x48, 0x83, 0xEC, 0x20, 0xE8];
const META_SIG: [u8; 12] = [
    0x89, 0xC8, 0x25, 0x00, 0x00, 0x3E, 0x00, 0x3D, 0x00, 0x00, 0x06, 0x00,
];
const STRIP_SIG: [u8; 16] = [
    0x41, 0x56, 0x56, 0x57, 0x55, 0x53, 0x48, 0x83, 0xEC, 0x30, 0x48, 0x85, 0xC9, 0x74, 0x48, 0x83,
];
const STRIP_FLAGS: u8 = 0x1D;

/// Clothing that covers the body (underwear included): off only a ped with both body layers.
const COVERING: &[u32] = &[
    0x768BC00A, 0x3E3E663E, 0xC78A7E1B, 0xA997270C, 0x05028601, 0xF8B760F6, 0xB26E035D, 0x156C4292,
    0x8BE5B104, 0x1FA32872, 0x12E116B2, 0xDBF778A1, 0x1B3E549C, 0xD0C4E8D3, 0xC4F25EB5, 0xB7174333,
    0x2530336D, 0x1D36A415, 0x3F50F104, 0xCDC8E407, 0xC18815D6, 0x690FFEE0, 0x2CAA4535, 0x332E92D8,
    0x70D4BE6A, 0x0818A780, 0x7C3C43E7, 0xB82D0DBA, 0xAD664D61, 0x53D302D9, 0xE06D30CE, 0xECE2D351,
    0x9DEBFCC2, 0x485EE834, 0x52B16A2E, 0x995B4F19, 0xAC641C9A, 0x69BE105F, 0x58FED40C, 0xE067789F,
    0xF6DA9DB6, 0x98647411, 0x596DBAB8, 0xF6D4976D, 0x1D4C528A, 0xC9A23663, 0xAED56539, 0x917311A8,
    0x49C12CE0, 0xF5D208E9, 0xA0E3AB7F, 0xDAB87ACE, 0xFC364CF7, 0xD7C6BADD, 0xC694E875, 0xF861E7CA,
    0x777EC6EF, 0x2393DFC8, 0xABDEF141, 0x7B420F92, 0x0F8C1911, 0x6034E61E, 0xEABE0032, 0xBF41715D,
    0x8947A41C, 0xF8BB65BE, 0xD61925EE, 0x67C09EC8, 0x23858DCE, 0xDF42DDF8, 0x12805080, 0x8E88BCDE,
    0xF31023B4, 0xD8814344,
];
/// Accessories (hats, glasses, jewellery, bags, holsters...): off any ped.
const ACCESSORIES: &[u32] = &[
    0x9925C067, 0x1D79B81C, 0xF9C3EB12, 0x119F1244, 0xFC12C26E, 0x6AA98185, 0x7505EF42, 0xAD29236E,
    0xD06BD5B2, 0xD49A5421, 0xBE054C73, 0x1C1DD8CE, 0x7A4CDFC3, 0xBD36AE49, 0x3599A872, 0xBCC9A791,
    0xC721C2AB, 0x29972BF5, 0xCDD4AEB5, 0x1B59D99E, 0x589AD0AE, 0x83258230, 0x515C25F5, 0xD252B18F,
    0xB8F8D0AE, 0x2406AF37, 0x5519B61A, 0x5FC29285, 0xFE75E818, 0xE55253E8, 0x284F1925, 0xC9789984,
    0x357638EA, 0x7939AA29, 0x804BC50D, 0x7B434C9A, 0xE42FA6F7, 0x7FE84E9E, 0xFA35111F, 0x5B72184A,
    0x1B2AE76C, 0x0F334493, 0x4835F342, 0x3F7F3587, 0x35BC0933, 0x3ABFC3EE, 0xF833735A, 0xF463F569,
    0x3620668E, 0x5374A87E, 0x98C1C4CE, 0xAE0CADF3, 0x2BBA24D3, 0x71C2EC23, 0x041E206D, 0x877A2CF7,
    0x81332D8C, 0x507C807D, 0x76F0E272, 0x35C97FE3, 0x1D59E7C9, 0x9BD332FB, 0x2BEF17A5, 0x3EFBF17A,
    0xE193801E, 0xF6C29CF8, 0x423D8367, 0xECA1A362, 0x95C392B3, 0x813B3D06, 0xA0D27180, 0x874E227F,
    0x1C25FCFF, 0x8D150D40, 0xB699A081, 0x5FA93914, 0xB57E3AA1, 0x9B20585A, 0x6A3525F3, 0xBC87A0F7,
    0xF8F6EA7D, 0xB6AA477F, 0x36F78B53, 0x198C9A6E, 0xBB96160D, 0x1ED4D745, 0x75060BED, 0x9899D996,
    0xA478703E, 0x6D7004FE, 0x3E433B5F, 0xEF9F3DC2, 0x46B0D46F, 0x25EDE02A, 0xBF718B3A, 0xD2F55047,
    0x398A31B5,
];
/// joaat of basetops, basebottoms, bodyuppers, bodylowers.
const BASE_TOPS: u32 = 0x3459_6CE1;
const BASE_BOTTOMS: u32 = 0x4E34_7DC1;
const BODY_UPPERS: u32 = 0x3817_131D;
const BODY_LOWERS: u32 = 0x4492_5BFD;

fn read_u32(at: usize) -> Option<u32> {
    read(at, 4).map(|b| u32::from_le_bytes(b[..4].try_into().unwrap_or_default()))
}
fn read_usize(at: usize) -> Option<usize> {
    read(at, 8).map(|b| u64::from_le_bytes(b[..8].try_into().unwrap_or_default()) as usize)
}

/// The three routines are where 1.0.2.1 has them (checked once).
fn strip_ready(base: usize) -> bool {
    static OK: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *OK.get_or_init(|| {
        let same = |at: usize, sig: &[u8]| read(base + at, sig.len()).is_some_and(|b| b == sig);
        let ok = same(RESOLVE_AT, &RESOLVE_SIG)
            && same(META_AT, &META_SIG)
            && same(STRIP_AT, &STRIP_SIG);
        tracing::debug!(ok, "companion: MetaPed routines checked");
        ok
    })
}

/// The ped's object and its MetaPed object (looked up every time: a ped can be rebuilt).
fn ped_objects(base: usize, t: Ent) -> Option<(usize, usize)> {
    #[repr(C, align(16))]
    struct Ref([u64; 2]);
    let r = Ref(t.0);
    // SAFETY: the resolver the ped natives use, given a 16-byte reference as they give it; it
    // returns null for anything that is not a ped. Script thread (only `tick` calls).
    let ped = unsafe {
        std::mem::transmute::<usize, unsafe extern "system" fn(*const Ref) -> usize>(
            base + RESOLVE_AT,
        )(&r)
    };
    if ped < 0x1_0000 {
        return None;
    }
    let ecs = read_u32(ped + 0x9C).filter(|e| *e != 0)?;
    // SAFETY: looks the handle up in the game's own tables (checks its type bits first); null
    // when the ped has no MetaPed look.
    let meta = unsafe {
        std::mem::transmute::<usize, unsafe extern "system" fn(u32) -> usize>(base + META_AT)(ecs)
    };
    (meta >= 0x1_0000).then_some((ped, meta))
}

/// The ECS lookup `SET_PED_CAN_TELEPORT_TO_GROUP_LEADER`'s code (`0x4BE1A70`) writes its flag
/// through (`[component + 0xE40]`) without checking it is there: for a ped without that
/// component the native read address 0xE40 and the game crashed (seen 2026-12-12). Its first
/// bytes: `mov eax, ecx ; and eax, 3E0000h`.
const GROUP_FLAGS_AT: usize = 0x04FA_1860;
const GROUP_FLAGS_SIG: [u8; 7] = [0x8B, 0xC1, 0x25, 0x00, 0x00, 0x3E, 0x00];

/// Whether `t` has the component that native writes (false when unsure: the flag is skipped).
fn has_group_flags(t: Ent) -> bool {
    let base = BASE.load(Relaxed);
    static OK: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    let ok = *OK.get_or_init(|| {
        read(base + RESOLVE_AT, RESOLVE_SIG.len()).as_deref() == Some(&RESOLVE_SIG[..])
            && read(base + GROUP_FLAGS_AT, GROUP_FLAGS_SIG.len()).as_deref()
                == Some(&GROUP_FLAGS_SIG[..])
    });
    if !ok {
        return false;
    }
    #[repr(C, align(16))]
    struct Ref([u64; 2]);
    let r = Ref(t.0);
    // SAFETY: as in `ped_objects`: the ped natives' resolver on a 16-byte reference (null for
    // anything not a ped). Script thread.
    let ped = unsafe {
        std::mem::transmute::<usize, unsafe extern "system" fn(*const Ref) -> usize>(
            base + RESOLVE_AT,
        )(&r)
    };
    if ped < 0x1_0000 {
        return false;
    }
    let Some(ecs) = read_u32(ped + 0x9C).filter(|e| *e != 0) else {
        return false;
    };
    // SAFETY: a lookup in the game's tables only (checked bytes above): null when absent.
    let component = unsafe {
        std::mem::transmute::<usize, unsafe extern "system" fn(u32) -> usize>(
            base + GROUP_FLAGS_AT,
        )(ecs)
    };
    component >= 0x1_0000
}

/// The categories of every component the ped wears (None: unreadable).
fn worn(meta: usize) -> Option<Vec<u32>> {
    let count = read_u32(meta + 0x160)? as usize;
    if count > 512 {
        return None;
    }
    let mut out = Vec::with_capacity(count);
    for i in 0..count {
        let block = read_usize(meta + 0x168 + (i / 3) * 8)?;
        let def = read_usize(block + (i % 3) * 0x28)?;
        out.push(read_u32(def + 0x54)?);
    }
    Some(out)
}

/// What comes off: every accessory, and the clothes too when both body layers are under them.
fn to_strip(worn: &[u32]) -> (Vec<u32>, bool) {
    let has = |c| worn.contains(&c);
    let body = (has(BASE_TOPS) && has(BASE_BOTTOMS)) || (has(BODY_UPPERS) && has(BODY_LOWERS));
    let mut out: Vec<u32> = Vec::new();
    for &c in worn {
        let take = ACCESSORIES.contains(&c) || (body && COVERING.contains(&c));
        if take && !out.contains(&c) {
            out.push(c);
        }
    }
    (out, body)
}

/// Takes these categories off the ped, through the game's own routine.
fn strip(base: usize, ped: usize, categories: &[u32]) {
    #[repr(C)]
    struct Slice {
        categories: *const u32,
        count: u32,
        reserved: u32,
    }
    let s = Slice {
        categories: categories.as_ptr(),
        count: categories.len() as u32,
        reserved: 0,
    };
    // SAFETY: checked first bytes; called as the game calls it (ped object, category slice, no
    // output, flags), on the script thread, with the ped just resolved.
    unsafe {
        std::mem::transmute::<usize, unsafe extern "system" fn(usize, *const Slice, *mut u8, u8)>(
            base + STRIP_AT,
        )(ped, &s, std::ptr::null_mut(), STRIP_FLAGS)
    };
}

/// The undressed peds: the outfit collection that keeps what they wore (to put it back).
static UNDRESSED: Mutex<Vec<(Ent, u32)>> = Mutex::new(Vec::new());
/// Taken off, to be checked again (the game rebuilds the look over the next frames): the ped,
/// the categories, when, and whether they were already taken off a second time.
static STRIPPING: Mutex<Option<(Ent, Vec<u32>, u64, bool)>> = Mutex::new(None);

/// The ped aimed at (else the current companion): takes its clothes off, or puts back what it wore.
fn toggle_clothes(s: &State, me: Ent) {
    let base = BASE.load(Relaxed);
    let Some(t) = aimed(me)
        .filter(|p| *p != me)
        .or_else(|| s.all().first().copied())
    else {
        say("Mire no NPC e escolha de novo (LT + ←).", false);
        return;
    };
    if !yes(IS_PED_HUMAN, &[E(t)]) {
        say("Só com pessoas.", false);
        return;
    }
    let mut undressed = UNDRESSED.lock().unwrap_or_else(|e| e.into_inner());
    undressed.retain(|(p, kept)| {
        let alive = yes(DOES_ENTITY_EXIST, &[E(*p)]);
        if !alive {
            call(RELEASE_OUTFIT_COLLECTION, &[I(i64::from(*kept))], 0);
        }
        alive
    });
    if let Some(i) = undressed.iter().position(|(p, _)| *p == t) {
        let (_, kept) = undressed.remove(i);
        let dressed = yes(
            FORCE_APPLY_OUTFIT_FROM_COLLECTION_TO_PED,
            &[I(i64::from(kept)), I(0), E(t), I(0)],
        );
        call(RELEASE_OUTFIT_COLLECTION, &[I(i64::from(kept))], 0);
        tracing::debug!(?t, dressed, "companion: clothes back");
        say(
            if dressed {
                "Devolvendo a roupa…"
            } else {
                "O jogo não devolveu a roupa."
            },
            dressed,
        );
        return;
    }
    if !strip_ready(base) {
        say(
            "As rotinas de roupa do jogo não batem com a versão 1.0.2.1.",
            false,
        );
        return;
    }
    let Some((ped, meta)) = ped_objects(base, t) else {
        say("Esse NPC não tem visual de peças (MetaPed).", false);
        return;
    };
    let Some(before) = worn(meta) else {
        say("Não deu para ler as peças desse NPC.", false);
        return;
    };
    let (cats, body) = to_strip(&before);
    tracing::debug!(
        ?t,
        worn = before.len(),
        taking = cats.len(),
        body,
        "companion: clothes off"
    );
    if cats.is_empty() {
        say(
            if body {
                "Esse NPC já está sem roupa."
            } else {
                "Esse NPC não tem corpo sob a roupa (só acessórios saem) e não tem acessórios."
            },
            false,
        );
        return;
    }
    // What it wore, to put back on the next press.
    let kept = call(REQUEST_OUTFIT_COLLECTION, &[], 1)[0] as u32;
    if yes(COPY_PED_OUTFIT_TO_COLLECTION, &[E(t), I(i64::from(kept))]) {
        undressed.push((t, kept));
    } else {
        call(RELEASE_OUTFIT_COLLECTION, &[I(i64::from(kept))], 0);
    }
    strip(base, ped, &cats);
    *STRIPPING.lock().unwrap_or_else(|e| e.into_inner()) = Some((t, cats, millis() + 700, false));
    if !body {
        say(
            "Esse NPC usa a pele na própria roupa: só os acessórios saem.",
            true,
        );
    }
}

/// Reads the stripped ped again after a moment: anything back comes off once more, then reports.
fn clothes_tick() {
    let mut pending = STRIPPING.lock().unwrap_or_else(|e| e.into_inner());
    let Some((t, cats, at, again)) = pending.as_mut() else {
        return;
    };
    if millis() < *at {
        return;
    }
    let base = BASE.load(Relaxed);
    let t = *t;
    let now = yes(DOES_ENTITY_EXIST, &[E(t)])
        .then(|| ped_objects(base, t))
        .flatten()
        .and_then(|(ped, meta)| worn(meta).map(|w| (ped, w)));
    let Some((ped, now)) = now else {
        *pending = None;
        return;
    };
    let back: Vec<u32> = cats.iter().copied().filter(|c| now.contains(c)).collect();
    if !back.is_empty() && !*again {
        tracing::debug!(
            ?t,
            back = back.len(),
            "companion: clothes back after the rebuild; again"
        );
        strip(base, ped, &back);
        *again = true;
        *at = millis() + 1500;
        return;
    }
    let off = cats.len() - back.len();
    tracing::debug!(?t, off, back = back.len(), "companion: clothes checked");
    say(
        &if back.is_empty() {
            format!("Roupa tirada ({off} peças). Repita no NPC para devolver.")
        } else {
            format!(
                "Saíram {off} peças; {} voltaram. Repita para devolver.",
                back.len()
            )
        },
        off > 0,
    );
    *pending = None;
}

// ---------------------------------------------------------------- teleport

/// F8: the player (in their vehicle, if in one) to the waypoint set on the map, by the game's own
/// teleport (it loads the place and puts the player on the ground). The companions in the group
/// come along as the group brings them.
fn teleport(me: Ent) {
    if !yes(IS_WAYPOINT_ACTIVE, &[]) {
        say("Marque um ponto no mapa primeiro (depois F8).", false);
        return;
    }
    let r = call(GET_WAYPOINT_COORDS, &[], 2);
    let point = (
        f32::from_bits(r[0] as u32),
        f32::from_bits((r[0] >> 32) as u32),
        f32::from_bits(r[1] as u32),
    );
    if point.0 == 0.0 && point.1 == 0.0 {
        say("Não consegui ler o ponto do mapa.", false);
        return;
    }
    if yes(IS_PLAYER_TELEPORT_ACTIVE, &[]) {
        say("Já teleportando…", false);
        return;
    }
    // Player, place, heading, then (as the engine's other titles name them) keep the vehicle,
    // snap to the ground, fade, and two more left off.
    call(
        START_PLAYER_TELEPORT,
        &[
            I(0),
            I(r[0] as i64),
            I(r[1] as i64),
            F(0.0),
            B(true),
            B(true),
            B(true),
            B(false),
            B(false),
        ],
        0,
    );
    let active = yes(IS_PLAYER_TELEPORT_ACTIVE, &[]);
    tracing::debug!(?point, from = ?coords(me), active, "companion: teleport to the waypoint");
    say("Teleportando para o ponto do mapa…", true);
}

// ---------------------------------------------------------------- making people

/// The game's persistent characters (`+0x4fcd1c0` looks one up by its hash): the group count
/// (u32) here, the groups' address at +8; a group is 0x110 bytes, 16 control bytes then 16
/// entries of 0x10 (the hash, u32, at +0; the character's record at +8). A record has its model's
/// name (text) at +8 (`_GET_PERSCHAR_MODEL_NAME` hands that back) and its display name at +0xb8.
const PERSCHARS: usize = 0x78b_0dc0;

/// Text at `at` (printable, up to 64 bytes), if there is any.
fn text_at(at: u64) -> Option<String> {
    if at < 0x1_0000 {
        return None;
    }
    let mut out = String::new();
    for chunk in 0..4usize {
        let bytes = super::game::read(at as usize + chunk * 16, 16)?;
        for b in bytes {
            if b == 0 {
                return (out.len() >= 2).then_some(out);
            }
            if !(0x20..0x7f).contains(&b) {
                return None;
            }
            out.push(char::from(b));
        }
    }
    None
}

/// The persistent characters' hashes and names (the model's, else the display one, else the
/// hash), none before the world is loaded.
fn perschar_list() -> Vec<(String, u32)> {
    let base = BASE.load(Relaxed);
    let peek = super::game::peek;
    let groups = peek(base + PERSCHARS, 4).unwrap_or(0) as usize;
    let Some(at) = peek(base + PERSCHARS + 8, 8).filter(|a| *a != 0) else {
        return Vec::new();
    };
    let mut out = Vec::new();
    let mut shown = 0;
    for g in 0..groups.min(1 << 14) {
        let Some(group) = super::game::read(at as usize + g * 0x110, 0x110) else {
            continue;
        };
        for slot in 0..16 {
            if group[slot] & 0x80 != 0 {
                continue;
            }
            let o = 0x10 + slot * 0x10;
            let key = u32::from_le_bytes(group[o..o + 4].try_into().unwrap_or_default());
            let record = u64::from_le_bytes(group[o + 8..o + 16].try_into().unwrap_or_default());
            if key == 0 || record < 0x1_0000 {
                continue;
            }
            let model = peek(record as usize + 8, 8).and_then(text_at);
            let shown_name = peek(record as usize + 0xb8, 8).and_then(text_at);
            if shown < 12 {
                shown += 1;
                tracing::debug!(
                    key = format_args!("{key:08x}"),
                    record = format_args!("{record:#x}"),
                    ?model,
                    ?shown_name,
                    "companion: perschar"
                );
            }
            let name = match (model, shown_name) {
                (Some(m), Some(d)) if !d.eq_ignore_ascii_case(&m) => format!("{m} ({d})"),
                (Some(m), _) => m,
                (None, Some(d)) => d,
                (None, None) => format!("personagem {key:08x}"),
            };
            out.push((name, key));
        }
    }
    out.sort();
    out.dedup_by_key(|p| p.1);
    out
}

/// The families the "make" pages group the characters by: the name, and the name prefixes
/// (lower case).
const PED_FAMILIES: &[(&str, &[&str])] = &[
    ("Mulheres", &["a_f_"]),
    ("Homens", &["a_m_"]),
    ("Mulheres trabalhando", &["s_f_"]),
    ("Homens trabalhando", &["s_m_"]),
    ("Gangues", &["g_"]),
    (
        "Personagens da história",
        &["ig_", "cs_", "csb_", "u_", "hc_", "pc_"],
    ),
    ("Outros", &[""]),
];

/// The persistent characters by family, cached once the game has them.
fn ped_families() -> Vec<(String, Vec<(String, u32)>)> {
    static CACHE: Mutex<Vec<(String, Vec<(String, u32)>)>> = Mutex::new(Vec::new());
    let mut cache = CACHE.lock().unwrap_or_else(|e| e.into_inner());
    if !cache.is_empty() {
        return cache.clone();
    }
    let list = perschar_list();
    if list.is_empty() {
        return Vec::new();
    }
    let mut fams: Vec<(String, Vec<(String, u32)>)> = PED_FAMILIES
        .iter()
        .map(|(n, _)| ((*n).to_owned(), Vec::new()))
        .collect();
    let mut nameless = Vec::new();
    for (name, key) in list {
        if name.starts_with("personagem ") {
            nameless.push((name, key));
            continue;
        }
        let lower = name.to_ascii_lowercase();
        let i = PED_FAMILIES
            .iter()
            .position(|(_, pre)| pre.iter().any(|p| lower.starts_with(p)))
            .unwrap_or(PED_FAMILIES.len() - 1);
        fams[i].1.push((name, key));
    }
    fams.push(("Sem nome".to_owned(), nameless));
    fams.retain(|(_, l)| !l.is_empty());
    tracing::debug!(
        families = ?fams.iter().map(|(n, l)| (n.clone(), l.len())).collect::<Vec<_>>(),
        "companion: perschars read"
    );
    *cache = fams.clone();
    fams
}

/// Brings persistent character `hash` 2.5 m in front of the player the game's way (its index
/// looked up, made if there is none; let spawn; placed; spawned), then waits for its ped.
fn make_ped(s: &mut State, me: Ent, hash: u32) {
    if s.making.is_some() || s.copying.is_some() {
        say("Ainda criando o anterior…", false);
        return;
    }
    let h = || I(i64::from(hash));
    let mut index = call(QUERY_PERSCHAR_INDEX_FROM_HASH, &[h()], 2);
    let mut valid = yes(
        IS_PERSISTENT_CHARACTER_VALID,
        &[I(index[0] as i64), I(index[1] as i64)],
    );
    if !valid {
        index = call(CREATE_PERSISTENT_CHARACTER, &[h()], 2);
        valid = yes(
            IS_PERSISTENT_CHARACTER_VALID,
            &[I(index[0] as i64), I(index[1] as i64)],
        );
    }
    tracing::debug!(
        hash = format_args!("{hash:08x}"),
        index = format_args!("{:#x}/{:#x}", index[0], index[1]),
        valid,
        "companion: perschar index"
    );
    if !valid {
        say(
            &format!("O jogo não deu esse personagem ({hash:08x})."),
            false,
        );
        return;
    }
    let idx = || [I(index[0] as i64), I(index[1] as i64)];
    call(ENABLE_PERSISTENT_CHARACTER, &[h()], 0);
    call(ALLOW_PERSCHAR_SPAWN, &[h()], 0);
    let r = call(
        GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS,
        &[E(me), V(0.0, 2.5, 0.0)],
        2,
    );
    call(
        SET_PERSCHAR_POSITION,
        &[
            I(index[0] as i64),
            I(index[1] as i64),
            I(r[0] as i64),
            I(r[1] as i64),
        ],
        0,
    );
    let ped = call(FORCE_SPAWN_PERSCHAR, &idx(), 2);
    tracing::debug!(ped = ?ped, "companion: perschar spawn asked");
    s.making = Some((millis(), index[0], index[1]));
    say("Criando o personagem…", true);
}

/// While a persistent character is being made: its ped, once there, becomes a companion (up to
/// 15 s).
fn find_made(s: &mut State, me: Ent) {
    let Some((since, a, b)) = s.making else {
        return;
    };
    let idx = || [I(a as i64), I(b as i64)];
    let ped = ent(GET_PERSCHAR_PED_INDEX, &idx());
    if ped.some() && yes(DOES_ENTITY_EXIST, &[E(ped)]) {
        s.making = None;
        tracing::debug!(?ped, "companion: perschar ped there");
        if s.all().contains(&ped) || ped == me {
            // A persistent character is one ped: another of them is a copy (same model, its
            // outfit put on).
            start_copy(s, ped, me);
            return;
        }
        if distance(ped, me) > 30.0 {
            let (x, y, z) = coords(me);
            call(
                SET_ENTITY_COORDS,
                &[
                    E(ped),
                    V(x + 1.5, y + 1.5, z),
                    B(false),
                    B(false),
                    B(false),
                    B(false),
                    B(false),
                ],
                0,
            );
        }
        recruit(s, ped, me);
        return;
    }
    if millis().saturating_sub(since) > 15_000 {
        s.making = None;
        say(
            "O jogo não criou o personagem em 15 s (talvez não possa aparecer agora).",
            false,
        );
    } else if millis().saturating_sub(since) % 3_000 < 40 {
        call(FORCE_SPAWN_PERSCHAR, &idx(), 2);
    }
}

// ---------------------------------------------------------------- copies

/// A copy of a ped the game is making.
///
/// GTA VI makes peds with an async native that wants the task type of the calling script's
/// program; Kerosene's `spawn.cpp` (github.com/ACDevkit/Kerosene, after ViceHook's
/// `docs/SPAWNING.md`) found the program through the game's TLS block (a script context at
/// +0x1478 whose vtable's fn[4] gives the program, with its type ranges at +0x144/+0x148), the
/// ped task type's token in them, then: `_CREATE_PED_OUTFIT_VARIANT` (14 cells) gives a task,
/// held with the engine's strong-handle helper while it runs, until its status (+0x10, bits
/// 16..24) is 5: the ped is at +0x28, an error at +0x20. Addresses are 1.0.2.1's (only build
/// whose natives [`install`] accepts).
struct Copying {
    since: u64,
    /// The ped copied (its outfit goes on the copy).
    source: Ent,
    /// The strong handle the helper filled (stays put while the task runs).
    holder: Box<[u64; 4]>,
    /// The game's TLS slot the program was found through.
    slot: usize,
}

const PIN_AT: usize = 0x381_A110;
const UNPIN_AT: usize = 0x205_D410;
/// The ped create-task type (Kerosene's `kPedTask`).
const PED_TASK: u64 = 0x50C4_00F3_3D4A_0D55;
/// The TLS slot found last (-1: none yet).
static TLS_SLOT: AtomicI64 = AtomicI64::new(-1);

type Pin = unsafe extern "system" fn(*mut u64, usize);

/// The game's TLS block `slot` of this OS thread.
fn tls_block(slot: usize) -> Option<usize> {
    let tls: usize;
    // SAFETY: reads this thread's TEB field ThreadLocalStoragePointer (gs:[0x58]), nothing more.
    unsafe {
        std::arch::asm!("mov {}, gs:[0x58]", out(reg) tls, options(nostack, readonly, preserves_flags))
    };
    if tls == 0 {
        return None;
    }
    read_usize(tls + slot * 8).filter(|b| *b > 0x10000)
}

/// The script program the create task would use, found through TLS slot `slot`.
fn program_via(base: usize, slot: usize) -> Option<usize> {
    let end = read_u32(base + 0x3c)
        .and_then(|pe| read_u32(base + pe as usize + 0x50))
        .filter(|size| *size > 0x100_0000)
        .map_or(base + 0x1000_0000, |size| base + size as usize);
    let in_image = |p: usize| p >= base && p < end;
    let blk = tls_block(slot)?;
    let ctx = read_usize(blk + 0x1478).filter(|c| *c > 0x10000)?;
    let vt = read_usize(ctx).filter(|v| in_image(*v))?;
    let f4 = read_usize(vt + 0x20).filter(|f| in_image(*f))?;
    // SAFETY: the script context's own virtual (fn[4]: its program), as the game's task builder
    // calls it; the context and its vtable checked to be the game's.
    let prog = unsafe { std::mem::transmute::<usize, unsafe extern "system" fn(usize) -> usize>(f4)(ctx) };
    if prog < 0x10000 {
        return None;
    }
    let count = read_u32(prog + 0x144)?;
    let table = read_usize(prog + 0x148)?;
    ((1..=64).contains(&count) && read(table, 24).is_some()).then_some(prog)
}

/// The token of task type `kind` in program `prog`'s type ranges.
fn token_for(prog: usize, kind: u64) -> Option<u32> {
    let count = read_u32(prog + 0x144)?;
    let table = read_usize(prog + 0x148)?;
    for i in 0..count.min(64) as usize {
        let e = table + i * 24;
        let Some(recs) = read_usize(e).and_then(|r| read_usize(r + 0x30)) else {
            continue;
        };
        let (Some(lo), Some(hi)) = (read_u32(e + 0x10), read_u32(e + 0x14)) else {
            continue;
        };
        if recs == 0 || hi <= lo || hi - lo > 200_000 {
            continue;
        }
        let mut first = lo;
        while first < hi {
            let n = (hi - first).min(1024);
            let Some(bytes) = read(recs + (first - lo) as usize * 136, n as usize * 136) else {
                break;
            };
            for t in 0..n as usize {
                let o = t * 136 + 0x10;
                if bytes.get(o..o + 8).map(|b| u64::from_le_bytes(b.try_into().unwrap_or_default()))
                    == Some(kind)
                {
                    return Some(first + t as u32);
                }
            }
            first += n;
        }
    }
    None
}

/// Where strong handle `handle`'s object is now (the script heap moves objects).
fn resolve_strong(slot: usize, handle: u32) -> Option<usize> {
    let heap = read_usize(tls_block(slot)? + 0x1470).filter(|h| *h != 0)?;
    let slots = read_usize(heap + 0x1610).filter(|s| *s != 0)?;
    let stride = read_u32(heap + 0x161C).filter(|s| *s != 0)? as usize;
    let at = read_usize(slots + ((handle >> 4) & 0xFF_FFFF) as usize * stride)? & 0x00FF_FFFF_FFFF_FFFF;
    (at != 0).then_some(at)
}

/// Starts a copy of `source` (same model) 2 m in front of the player, facing them.
fn start_copy(s: &mut State, source: Ent, me: Ent) {
    if s.copying.is_some() {
        say("Ainda fazendo a cópia anterior…", false);
        return;
    }
    let base = BASE.load(Relaxed);
    let key = call(GET_ENTITY_MODEL, &[E(source)], 1)[0];
    let cached = TLS_SLOT.load(Relaxed);
    let found = (cached >= 0)
        .then(|| cached as usize)
        .into_iter()
        .chain(0..128)
        .find_map(|slot| program_via(base, slot).map(|p| (slot, p)));
    let Some((slot, prog)) = found else {
        tracing::debug!("companion: copy: no script program on any TLS slot");
        say("Não deu para copiar: o jogo não mostrou o programa de script.", false);
        return;
    };
    if cached != slot as i64 {
        tracing::debug!(slot, "companion: the game's TLS slot");
        TLS_SLOT.store(slot as i64, Relaxed);
    }
    let Some(token) = token_for(prog, PED_TASK) else {
        tracing::debug!(prog = format_args!("{prog:#x}"), "companion: copy: no ped task type");
        say("Não deu para copiar: este script do jogo não cria pessoas.", false);
        return;
    };
    let at = call(GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS, &[E(me), V(1.0, 2.0, 0.0)], 2);
    let heading = (f32::from_bits(call(GET_ENTITY_HEADING, &[E(me)], 1)[0] as u32) + 180.0) % 360.0;
    // The game's own calls (Kerosene): model, position, heading, true, false, true, (unread),
    // a per-call u64 (0), -15793149, true, two cells (0, 0), the type token.
    let cells: [u64; 14] = [
        key,
        at[0],
        at[1] & 0xFFFF_FFFF,
        u64::from(heading.to_bits()),
        1,
        0,
        1,
        0,
        0,
        u64::from(-15_793_149i32 as u32),
        1,
        0,
        0,
        u64::from(token),
    ];
    let args: Vec<Arg> = cells.iter().map(|c| I(*c as i64)).collect();
    let task = call(CREATE_PED_OUTFIT_VARIANT, &args, 1)[0] as usize;
    tracing::debug!(
        key = format_args!("{key:016x}"),
        slot,
        token,
        task = format_args!("{task:#x}"),
        "companion: copy asked"
    );
    if task < 0x10000 || read(task, 0x40).is_none() {
        say("O jogo não começou a cópia.", false);
        return;
    }
    let mut holder = Box::new([0u64; 4]);
    // SAFETY: the engine's strong-handle helper (1.0.2.1), on the task it just gave, from the
    // script thread, as Kerosene calls it; `holder` stays where it is until it is let go.
    unsafe { std::mem::transmute::<usize, Pin>(base + PIN_AT)(holder.as_mut_ptr(), task) };
    if holder[0] as u32 == 0 {
        say("O jogo não segurou a cópia.", false);
        return;
    }
    s.copying = Some(Copying {
        since: millis(),
        source,
        holder,
        slot,
    });
    say("Fazendo uma cópia do personagem…", true);
}

/// Puts `source`'s outfit on `ped` (through an outfit collection).
fn dress_like(ped: Ent, source: Ent) -> bool {
    let kept = call(REQUEST_OUTFIT_COLLECTION, &[], 1)[0] as u32;
    let dressed = yes(COPY_PED_OUTFIT_TO_COLLECTION, &[E(source), I(i64::from(kept))])
        && yes(
            FORCE_APPLY_OUTFIT_FROM_COLLECTION_TO_PED,
            &[I(i64::from(kept)), I(0), E(ped), I(0)],
        );
    call(RELEASE_OUTFIT_COLLECTION, &[I(i64::from(kept))], 0);
    dressed
}

/// While a copy is being made: once the task is done, the ped is shown, dressed as the
/// original and becomes a companion (up to 15 s; a task still running then is left held, as
/// letting it go corrupted the heap in ViceHook's tests).
fn copy_tick(s: &mut State, me: Ent) {
    let Some(c) = s.copying.as_ref() else {
        return;
    };
    let done = resolve_strong(c.slot, c.holder[0] as u32)
        .and_then(|at| read(at, 0x40))
        .map(|q| {
            let w = |i: usize| u64::from_le_bytes(q[i * 8..i * 8 + 8].try_into().unwrap_or_default());
            ((w(2) >> 16) & 0xff, w(4), Ent([w(5), w(6)]))
        })
        .filter(|(status, _, _)| *status == 5);
    let Some((_, err, ped)) = done else {
        if millis().saturating_sub(c.since) > 15_000 {
            if let Some(c) = s.copying.take() {
                Box::leak(c.holder);
            }
            say("O jogo não terminou a cópia em 15 s.", false);
        }
        return;
    };
    let Some(mut c) = s.copying.take() else {
        return;
    };
    // SAFETY: as in `start_copy`: the helper lets the finished task go.
    unsafe {
        std::mem::transmute::<usize, Pin>(BASE.load(Relaxed) + UNPIN_AT)(c.holder.as_mut_ptr(), 0)
    };
    tracing::debug!(err, ?ped, "companion: copy done");
    if err != 0 || !ped.some() || !yes(DOES_ENTITY_EXIST, &[E(ped)]) {
        say("O jogo recusou a cópia.", false);
        return;
    }
    call(SET_ENTITY_VISIBLE, &[E(ped), B(true)], 0);
    let dressed = dress_like(ped, c.source);
    tracing::debug!(dressed, "companion: copy dressed");
    recruit(s, ped, me);
}

// ---------------------------------------------------------------- kiss and hug

/// joaat, as the game hashes names (lower case).
pub(super) fn joaat(s: &str) -> u32 {
    let mut h: u32 = 0;
    for b in s.bytes() {
        h = h.wrapping_add(u32::from(b.to_ascii_lowercase()));
        h = h.wrapping_add(h << 10);
        h ^= h >> 6;
    }
    h = h.wrapping_add(h << 3);
    h ^= h >> 11;
    h.wrapping_add(h << 15)
}

/// What a menu item has the companion (and/or the player) do.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Act {
    /// Use the nearest place the game has for something (a stripper pole, a stage, a bar
    /// stool, a bench…): `TASK_USE_NEAREST_SCENARIO_TO_COORD`.
    Nearest,
    /// A scenario type by name (`TASK_START_SCENARIO_IN_PLACE_HASH` with its joaat).
    Scenario(&'static str),
    /// A scenario type by its hash (one copied from another ped).
    Hash(u32),
    /// Read the scenario type the ped aimed at is using, keep it in the menu, and do it.
    Copy,
    /// Make a ped of this type in front of the player; it becomes a companion.
    Spawn(u32),
    /// Take the clothes off the ped aimed at (its base outfit put on it), or put them back.
    Undress,
    /// An anim scene of the game's, by its whole name (a test: made with `CREATE_ANIM_SCENE`).
    Scene(&'static str),
    /// One of Lucia and Jason's interactions, by the name's tail (a test, as [`Act::Scene`]).
    Couple(&'static str),
}

/// Scenes tried as tests (they are made, but nobody is put in them yet).
const TESTS: &[(&str, Act)] = &[
    (
        "Dança particular p/ você (jogando de Jason)",
        Act::Scene("scripted@businesses@strip_club@joh@club_joh_vip_player_private_dance@jason"),
    ),
    (
        "Dança particular p/ você (jogando de Lucia)",
        Act::Scene("scripted@businesses@strip_club@joh@club_joh_vip_player_private_dance@lucia"),
    ),
    ("Beijo carinhoso", Act::Couple("kissing@tender_kiss")),
    ("Beijo apaixonado", Act::Couple("kissing@passionate_kiss")),
    ("Abraço brincalhão", Act::Couple("playful_hugging@var01")),
    ("Abraçados", Act::Couple("hold@hugging@var01")),
    ("Dança sensual (casal)", Act::Couple("dance_sexy@var01")),
];

/// The scenario families ("cenário mãe") the menu groups the catalog by: the name, and whether
/// a scenario belongs (tried in order; the first that takes it has it).
const FAMILIES: &[(&str, fn(&str) -> bool)] = &[
    ("Strip / sensual", |n| {
        n.contains("twerk") || n.contains("stripper") || n.contains("flirty") || n.contains("sexy")
    }),
    ("Dançar", |n| n.contains("dance")),
    ("Em dupla (buddy)", |n| n.starts_with("buddy_")),
    ("Compartilhados (shared)", |n| n.starts_with("shared_")),
    ("Sentar", |n| {
        n.starts_with("sit_")
            || n.starts_with("lite_sit")
            || n.starts_with("rsp_sit")
            || n.starts_with("beachchair")
            || n.starts_with("itemuse_sit")
    }),
    ("Deitar", |n| {
        n.starts_with("lying_") || n.contains("_lying")
    }),
    ("Encostar", |n| {
        n.starts_with("lean_") || n.contains("_lean")
    }),
    ("Academia e objetos", |n| n.starts_with("prop_")),
    ("Em pé", |n| {
        n.starts_with("stand_") || n.starts_with("itemuse_stand")
    }),
    ("Usar item", |n| n.starts_with("itemuse_")),
    ("Carregar / pegar", |n| n.starts_with("carry_")),
    ("Agachar / ajoelhar / medo", |n| {
        n.starts_with("kneel") || n.starts_with("cower") || n.starts_with("squat")
    }),
    ("Veículos", |n| n.starts_with("vehicle_")),
    ("Nadar", |n| n.starts_with("swim_")),
    ("Outros", |_| true),
];

/// The catalog by family: each family's name and its scenarios' names.
fn families() -> &'static [(&'static str, Vec<&'static str>)] {
    static F: std::sync::OnceLock<Vec<(&'static str, Vec<&'static str>)>> =
        std::sync::OnceLock::new();
    F.get_or_init(|| {
        let mut v: Vec<(&str, Vec<&str>)> =
            FAMILIES.iter().map(|(n, _)| (*n, Vec::new())).collect();
        for name in super::scenarios::SCENARIOS {
            if let Some(i) = FAMILIES.iter().position(|(_, has)| has(name)) {
                v[i].1.push(name);
            }
        }
        v.retain(|(_, l)| !l.is_empty());
        v
    })
}

/// The action LT + d-pad left does.
static PICKED: Mutex<Act> = Mutex::new(Act::Copy);
/// Who does it: 0 she, 1 the player, 2 both.
static WHO: AtomicUsize = AtomicUsize::new(0);
const WHO_NAMES: [&str; 5] = ["a atual", "você", "a atual e você", "todas", "todas e você"];

/// The whole names for a couple's interaction: hers by her gender first.
fn couple_names(tail: &str, male: bool) -> [String; 2] {
    let jason = format!(
        "gameplay@locomotion@male_character@interactions@jason@relationship@with_lucia@{tail}"
    );
    let lucia = format!(
        "gameplay@locomotion@female_character@interactions@lucia@relationship@with_jason@{tail}"
    );
    if male { [jason, lucia] } else { [lucia, jason] }
}

/// Keeps the companion from reacting to the player (asking for room, backing off) while
/// `on`, and lets them react again after.
fn calm(t: Ent, on: bool) {
    call(SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, &[E(t), B(on)], 0);
    call(SET_ALLOW_AMBIENT_REACTIONS, &[E(t), B(!on)], 0);
    call(SET_BLOCK_PED_REACTIONS, &[E(t), I(i64::from(on))], 0);
    call(
        DISABLE_PED_AMBIENT_INTERACTIONS,
        &[E(t), I(i64::from(on))],
        0,
    );
}

/// Takes the companion out of the group's lead while she does something (the group would pull
/// her back to the player); [`stop_acting`] gives her back.
fn begin_acting(s: &mut State, t: Ent) {
    if !s.acted.contains(&t) {
        s.acted.push(t);
    }
    calm(t, true);
    call(REMOVE_PED_FROM_GROUP, &[E(t)], 0);
    call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
}

/// Stops what they (and the player) do; they follow again.
fn stop_acting(s: &mut State, me: Ent) {
    s.anim = None;
    LATE_REJOIN.store(0, Relaxed);
    if s.me_acting {
        s.me_acting = false;
        call(CLEAR_PED_TASKS, &[E(me), B(false), B(false)], 0);
    }
    for t in std::mem::take(&mut s.acted) {
        call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
        calm(t, false);
        if !s.waiting {
            join_ped(s, t, me);
        }
    }
}

/// The peds `WHO` names: the companions doing it, and whether the player does too.
fn who_does(s: &State) -> (Vec<Ent>, bool) {
    match WHO.load(Relaxed) % WHO_NAMES.len() {
        0 => (s.all().into_iter().take(1).collect(), false),
        1 => (Vec::new(), true),
        2 => (s.all().into_iter().take(1).collect(), true),
        3 => (s.all(), false),
        _ => (s.all(), true),
    }
}

/// Scenario hashes copied from other peds (oldest first), kept in a file between runs.
static COPIED: Mutex<Option<Vec<u32>>> = Mutex::new(None);

fn copied_file() -> Option<std::path::PathBuf> {
    let local = std::env::var_os("LOCALAPPDATA")?;
    Some(
        std::path::PathBuf::from(local)
            .join("bravice-larp")
            .join("companion_copied.txt"),
    )
}

/// The copied hashes (read from the file the first time).
fn copied() -> Vec<u32> {
    let mut c = COPIED.lock().unwrap_or_else(|e| e.into_inner());
    c.get_or_insert_with(|| {
        copied_file()
            .and_then(|f| std::fs::read_to_string(f).ok())
            .map(|t| {
                t.lines()
                    .filter_map(|l| u32::from_str_radix(l.trim().trim_start_matches("0x"), 16).ok())
                    .filter(|h| *h != 0)
                    .collect()
            })
            .unwrap_or_default()
    })
    .clone()
}

/// Keeps `hash` (once) and writes the file.
fn keep_copied(hash: u32) {
    let mut list = copied();
    if !list.contains(&hash) {
        list.push(hash);
    }
    if let Some(f) = copied_file() {
        let text: String = list.iter().map(|h| format!("{h:08x}\n")).collect();
        if let Err(e) = std::fs::write(&f, text) {
            tracing::warn!(error = %e, "companion: copied scenarios not saved");
        }
    }
    *COPIED.lock().unwrap_or_else(|e| e.into_inner()) = Some(list);
}

/// A scenario's name for `hash`, if the catalog has it.
fn scenario_name(hash: u32) -> Option<&'static str> {
    static BY_HASH: std::sync::OnceLock<std::collections::HashMap<u32, &'static str>> =
        std::sync::OnceLock::new();
    BY_HASH
        .get_or_init(|| {
            super::scenarios::SCENARIOS
                .iter()
                .map(|n| (joaat(n), *n))
                .collect()
        })
        .get(&hash)
        .copied()
}

/// What `act` is called on screen.
fn label_of(act: Act) -> String {
    match act {
        Act::Nearest => "Usar o lugar mais próximo (poste, palco, banco…)".to_owned(),
        Act::Scenario(n) => n.replace('_', " "),
        Act::Hash(h) => match scenario_name(h) {
            Some(n) => n.replace('_', " "),
            None => format!("copiada {h:08x}"),
        },
        Act::Copy => "COPIAR o que o NPC mirado faz".to_owned(),
        Act::Undress => "TIRAR / DEVOLVER a roupa do NPC mirado".to_owned(),
        Act::Spawn(h) => ped_families()
            .into_iter()
            .flat_map(|(_, l)| l)
            .find(|(_, k)| *k == h)
            .map_or_else(
                || format!("criar tipo {h:08x}"),
                |(n, _)| format!("criar {n}"),
            ),
        Act::Scene(_) | Act::Couple(_) => TESTS
            .iter()
            .find(|(_, a)| *a == act)
            .map(|(l, _)| format!("{l} [teste]"))
            .unwrap_or_default(),
    }
}

/// LT + d-pad left: does the action chosen, or stops what is being done.
fn start_anim(s: &mut State, me: Ent) {
    // Clothes are not an action that plays: it does not stop the others.
    if *PICKED.lock().unwrap_or_else(|e| e.into_inner()) == Act::Undress {
        toggle_clothes(s, me);
        return;
    }
    if !s.acted.is_empty() || s.me_acting || s.anim.is_some() {
        stop_acting(s, me);
        say("Parou.", true);
        return;
    }
    let t = s.companion;
    let mut act = *PICKED.lock().unwrap_or_else(|e| e.into_inner());
    if let Act::Spawn(hash) = act {
        make_ped(s, me, hash);
        return;
    }
    let (mut hers, mine) = who_does(s);
    // Aimed at a companion: that one does it (as LT+↑ picks whom to recruit or let go).
    if act != Act::Copy && !hers.is_empty() {
        if let Some(t) = aimed_companion(s, me) {
            hers = vec![t];
        }
    }
    let her = !hers.is_empty();
    if !her && !mine {
        say(
            "Você não tem companheira (mire em alguém e aperte LT+↑ / F2).",
            false,
        );
        return;
    }
    if act == Act::Copy {
        let Some(other) = aimed(me).filter(|p| !s.all().contains(p)) else {
            say(
                "Mire num NPC que esteja fazendo algo e aperte de novo.",
                false,
            );
            return;
        };
        let using = yes(IS_PED_USING_ANY_SCENARIO, &[E(other), B(false)]);
        let hash = call(GET_SCENARIO_TYPE_OF_POINT_PED_IS_USING, &[E(other)], 1)[0] as u32;
        tracing::debug!(
            using,
            hash = format_args!("{hash:08x}"),
            name = scenario_name(hash).unwrap_or("?"),
            "companion: copy"
        );
        if hash == 0 {
            say(
                "Esse NPC não está usando um cenário do jogo (não dá para copiar).",
                false,
            );
            return;
        }
        keep_copied(hash);
        act = Act::Hash(hash);
    }
    let label = label_of(act);
    for p in &hers {
        begin_acting(s, *p);
    }
    if mine {
        s.me_acting = true;
        call(CLEAR_PED_TASKS, &[E(me), B(false), B(false)], 0);
    }
    let mut peds = hers.clone();
    if mine {
        peds.push(me);
    }
    let mut hash = 0;
    match act {
        Act::Nearest => {
            for p in &peds {
                let (x, y, z) = coords(*p);
                call(
                    TASK_USE_NEAREST_SCENARIO_TO_COORD,
                    &[
                        E(*p),
                        V(x, y, z),
                        F(30.0),
                        I(0),
                        B(false),
                        B(false),
                        B(false),
                        B(false),
                    ],
                    0,
                );
            }
        }
        Act::Scenario(_) | Act::Hash(_) => {
            hash = match act {
                Act::Scenario(name) => joaat(name),
                Act::Hash(h) => h,
                _ => 0,
            };
            for p in &peds {
                call(
                    REQUEST_SCENARIO_TYPE_FOR_PED,
                    &[E(*p), I(i64::from(hash)), I(0), I(0)],
                    1,
                );
            }
        }
        Act::Scene(_) | Act::Couple(_) => {
            if her && distance(t, me) > 1.2 {
                call(
                    TASK_GO_TO_ENTITY,
                    &[E(t), E(me), I(4_000), F(0.7), F(1.0)],
                    0,
                );
            }
        }
        Act::Copy | Act::Spawn(_) | Act::Undress => {}
    }
    tracing::debug!(
        label,
        ?act,
        companions = hers.len(),
        mine,
        hash = format_args!("{hash:08x}"),
        "companion: act"
    );
    say(&format!("{label}… (LT+← de novo para parar)"), true);
    s.anim = Some(Anim {
        since: millis(),
        act,
        hash,
        started: false,
    });
}

/// Makes scene `name` as the game's scripts do (`hash, 0, 0, false, true`); the scene, or 0.
fn make_scene(name: &str) -> u64 {
    let hash = joaat(name);
    let h = i64::from(hash);
    let registered = yes(IS_ANIM_SCENE_REGISTERED, &[I(h)]);
    let can = yes(CAN_CREATE_ANIM_SCENE, &[I(h)]);
    let scene = if registered || can {
        call(CREATE_ANIM_SCENE, &[I(h), I(0), I(0), B(false), B(true)], 1)[0]
    } else {
        0
    };
    tracing::debug!(
        name,
        hash = format_args!("{hash:08x}"),
        registered,
        can,
        scene = format_args!("{scene:#x}"),
        "companion: anim scene"
    );
    scene
}

fn anim_step(s: &mut State, me: Ent) {
    let t = s.companion;
    let Some(mut a) = s.anim else { return };
    let label = label_of(a.act);
    let age = millis().saturating_sub(a.since);
    let mut peds = s.acted.clone();
    if s.me_acting {
        peds.push(me);
    }
    match a.act {
        Act::Scenario(_) | Act::Hash(_) if !a.started => {
            // Its assets first (up to 4 s), then the task.
            let loaded = yes(HAS_SCENARIO_TYPE_LOADED, &[I(i64::from(a.hash)), B(false)]);
            if !loaded && age < 4_000 {
                return;
            }
            for p in &peds {
                call(
                    TASK_START_SCENARIO_IN_PLACE_HASH,
                    &[
                        E(*p),
                        I(i64::from(a.hash)),
                        I(0),
                        B(true),
                        I(0),
                        F(-1.0),
                        B(false),
                    ],
                    0,
                );
            }
            a.started = true;
            a.since = millis();
            s.anim = Some(a);
        }
        Act::Nearest | Act::Scenario(_) | Act::Hash(_) => {
            // What the game says after a moment goes to the log; it keeps going either way
            // until LT + d-pad left again.
            if age < 2_500 {
                return;
            }
            s.anim = None;
            let using: Vec<bool> = peds
                .iter()
                .map(|p| yes(IS_PED_USING_ANY_SCENARIO, &[E(*p), B(false)]))
                .collect();
            tracing::debug!(label, ?using, "companion: scenario taken?");
        }
        Act::Scene(name) => {
            if age < 1_200 && distance(t, me) > 1.2 {
                return;
            }
            s.anim = None;
            if make_scene(name) == 0 {
                say(&format!("O jogo não tem a cena \"{label}\"."), false);
            }
        }
        Act::Couple(tail) => {
            if age < 1_200 && distance(t, me) > 1.2 {
                return;
            }
            s.anim = None;
            let male = yes(IS_PED_MALE, &[E(t)]);
            if !couple_names(tail, male).iter().any(|n| make_scene(n) != 0) {
                say(&format!("O jogo não tem a cena \"{label}\"."), false);
            }
        }
        Act::Copy | Act::Spawn(_) | Act::Undress => s.anim = None,
    }
}

// ---------------------------------------------------------------- the menu on screen

static MENU_OPEN: AtomicBool = AtomicBool::new(false);
/// The family open (`usize::MAX`: the first page).
static LEVEL: AtomicUsize = AtomicUsize::new(usize::MAX);
static CURSOR: AtomicUsize = AtomicUsize::new(0);
/// Where the cursor was on the first page (to come back to it).
static TOP_CURSOR: AtomicUsize = AtomicUsize::new(0);
/// When the note shown at the top goes away (ms; 0: none shows).
static NOTE_UNTIL: AtomicU64 = AtomicU64::new(0);

/// A row of the menu, and what choosing it does.
#[derive(Clone, Debug)]
enum Entry {
    Do(Act),
    Open(usize),
    Back,
    Who,
    /// The next companion becomes the current one.
    NextCompanion,
}

/// The rows of the page shown.
fn entries() -> Vec<(String, Entry)> {
    let level = LEVEL.load(Relaxed);
    let fams = families();
    if level == usize::MAX {
        let mut v = vec![
            (label_of(Act::Copy), Entry::Do(Act::Copy)),
            (label_of(Act::Undress), Entry::Do(Act::Undress)),
            (
                format!(
                    "Quem faz: {}",
                    WHO_NAMES[WHO.load(Relaxed) % WHO_NAMES.len()]
                ),
                Entry::Who,
            ),
            (
                format!(
                    "Trocar a companheira atual ({} no total)",
                    COMPANIONS.load(Relaxed)
                ),
                Entry::NextCompanion,
            ),
            (label_of(Act::Nearest), Entry::Do(Act::Nearest)),
        ];
        let copied = copied();
        if !copied.is_empty() {
            v.push((
                format!("▸ Copiadas ({})", copied.len()),
                Entry::Open(fams.len()),
            ));
        }
        for (i, (name, list)) in fams.iter().enumerate() {
            v.push((format!("▸ {name} ({})", list.len()), Entry::Open(i)));
        }
        v.push((
            format!("▸ Testes: dança particular e casal ({})", TESTS.len()),
            Entry::Open(fams.len() + 1),
        ));
        let peds = ped_families();
        for (i, (name, list)) in peds.iter().enumerate() {
            v.push((
                format!("▸ Criar NPC: {name} ({})", list.len()),
                Entry::Open(fams.len() + 2 + i),
            ));
        }
        v
    } else {
        let mut v = vec![("◂ Voltar".to_owned(), Entry::Back)];
        if level >= fams.len() + 2 {
            let peds = ped_families();
            if let Some((_, list)) = peds.get(level - fams.len() - 2) {
                v.extend(
                    list.iter()
                        .map(|(n, h)| (format!("criar {n}"), Entry::Do(Act::Spawn(*h)))),
                );
            }
            return v;
        }
        let acts: Vec<Act> = if level < fams.len() {
            fams[level].1.iter().map(|n| Act::Scenario(n)).collect()
        } else if level == fams.len() {
            copied().into_iter().map(Act::Hash).collect()
        } else {
            TESTS.iter().map(|(_, a)| *a).collect()
        };
        v.extend(acts.into_iter().map(|a| (label_of(a), Entry::Do(a))));
        v
    }
}

fn text_row(band: Band, column: u16, text: &str, tone: Tone) -> Row {
    Row {
        band,
        spans: vec![Span {
            column,
            text: text.to_owned(),
            tone,
        }],
    }
}

/// Shows the menu at the top of the screen, the rows around the cursor.
fn draw_menu() {
    const ROWS: usize = 14;
    let menu = entries();
    let cursor = CURSOR.load(Relaxed).min(menu.len() - 1);
    let picked = *PICKED.lock().unwrap_or_else(|e| e.into_inner());
    let first = cursor
        .saturating_sub(ROWS / 2)
        .min(menu.len().saturating_sub(ROWS));
    let level = LEVEL.load(Relaxed);
    let fams = families();
    let title = if level == usize::MAX {
        "Companheira · o que LT+← faz".to_owned()
    } else if level < fams.len() {
        fams[level].0.to_owned()
    } else if level == fams.len() {
        "Copiadas".to_owned()
    } else if level == fams.len() + 1 {
        "Testes".to_owned()
    } else {
        ped_families()
            .get(level - fams.len() - 2)
            .map_or_else(String::new, |(n, _)| format!("Criar NPC: {n}"))
    };
    let mut rows = vec![text_row(Band::Title, 1, &title, Tone::Heading)];
    for (i, (label, entry)) in menu.iter().enumerate().skip(first).take(ROWS) {
        let chosen = matches!(entry, Entry::Do(a) if *a == picked);
        let mark = if chosen { "● " } else { "  " };
        let band = if i == cursor {
            Band::Selected
        } else {
            Band::Plain
        };
        let tone = match entry {
            Entry::Open(_) | Entry::Back => Tone::Value,
            _ => Tone::Text,
        };
        rows.push(text_row(band, 1, &format!("{mark}{label}"), tone));
    }
    rows.push(text_row(Band::Rule, 0, "", Tone::Dim));
    rows.push(text_row(
        Band::Plain,
        1,
        &format!(
            "{} de {} · ↑↓ mover · A/→ escolher · B/← voltar",
            cursor + 1,
            menu.len()
        ),
        Tone::Dim,
    ));
    larp_gpu::overlay::show_note(Panel { columns: 56, rows }.fit(56));
}

fn open_menu() {
    MENU_OPEN.store(true, Relaxed);
    LEVEL.store(usize::MAX, Relaxed);
    CURSOR.store(TOP_CURSOR.load(Relaxed), Relaxed);
    NOTE_UNTIL.store(0, Relaxed);
    draw_menu();
}

/// Moves the cursor by `by` rows (wrapping).
fn menu_move(by: isize) {
    let n = entries().len() as isize;
    let c = CURSOR.load(Relaxed) as isize;
    CURSOR.store((c + by).rem_euclid(n) as usize, Relaxed);
    draw_menu();
}

/// A or d-pad right on the row under the cursor.
fn menu_choose() {
    let menu = entries();
    let c = CURSOR.load(Relaxed).min(menu.len() - 1);
    match menu[c].1.clone() {
        Entry::Do(a) => {
            *PICKED.lock().unwrap_or_else(|e| e.into_inner()) = a;
            if LEVEL.load(Relaxed) == usize::MAX {
                TOP_CURSOR.store(c, Relaxed);
            }
            MENU_OPEN.store(false, Relaxed);
            note(&format!("LT+← agora: {}", label_of(a)));
        }
        Entry::Open(i) => {
            TOP_CURSOR.store(c, Relaxed);
            LEVEL.store(i, Relaxed);
            CURSOR.store(1, Relaxed);
            draw_menu();
        }
        Entry::Back => menu_back(),
        Entry::Who => {
            WHO.store((WHO.load(Relaxed) + 1) % WHO_NAMES.len(), Relaxed);
            draw_menu();
        }
        Entry::NextCompanion => {
            ask(Ask::NextCompanion);
            MENU_OPEN.store(false, Relaxed);
            larp_gpu::overlay::hide_note();
        }
    }
}

/// B or d-pad left: up a page, or the menu closes.
fn menu_back() {
    if LEVEL.load(Relaxed) == usize::MAX {
        MENU_OPEN.store(false, Relaxed);
        larp_gpu::overlay::hide_note();
    } else {
        LEVEL.store(usize::MAX, Relaxed);
        CURSOR.store(TOP_CURSOR.load(Relaxed), Relaxed);
        draw_menu();
    }
}

/// A line at the top of the screen for a few seconds (not over the menu).
fn note(text: &str) {
    if MENU_OPEN.load(Relaxed) {
        return;
    }
    NOTE_UNTIL.store(millis() + 4_000, Relaxed);
    larp_gpu::overlay::show_note(
        Panel {
            columns: 40,
            rows: vec![text_row(Band::Plain, 1, text, Tone::Text)],
        }
        .fit(40),
    );
}

/// When the companion goes back to the group after an animation (ms; 0: nothing waits).
static LATE_REJOIN: AtomicU64 = AtomicU64::new(0);

fn rejoin(s: &mut State, me: Ent) {
    if !s.waiting && s.companion.some() {
        join(s, me);
    }
}

/// Run by the tick: the late rejoin after an animation.
fn late(s: &mut State, me: Ent) {
    let at = LATE_REJOIN.load(Relaxed);
    if at != 0 && millis() >= at {
        LATE_REJOIN.store(0, Relaxed);
        call(STOP_ANIM_TASK, &[E(s.companion), I(0), I(0), F(-2.0)], 0);
        calm(s.companion, false);
        rejoin(s, me);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_catalog_names_the_scenarios_copied_in_the_game() {
        for (hash, name) in [
            (0x183b_34ee, "stand_dance_rock_sexy_low"),
            (0x81495a48, "sit_chair_attable_drink_drunk"),
            (0x1704_788a, "itemuse_stand_feettogether_armsneutral"),
            (0x1c59_7ac0, "stand_dance_rock_drink_low"),
            (0x6bdd_e801, "stand_dance_rock_med"),
            (0x7801_796b, "stand_dance_rock_high"),
        ] {
            assert_eq!(scenario_name(hash), Some(name));
        }
        let total: usize = families().iter().map(|(_, l)| l.len()).sum();
        assert_eq!(total, crate::trainer::scenarios::SCENARIOS.len());
    }

    #[test]
    fn joaat_matches_the_games_names() {
        // From the community's hash database (game files).
        assert_eq!(
            joaat(
                "gameplay@locomotion@male_character@interactions@jason@relationship@with_lucia@kissing@tender_kiss"
            ),
            0x4bce02bf
        );
        assert_eq!(
            joaat(
                "gameplay@locomotion@female_character@interactions@lucia@relationship@with_jason@kissing@tender_kiss"
            ),
            0xf2690e24
        );
        assert_eq!(joaat("KISS"), 0x7c110fca);
    }

    #[test]
    fn cells_pack_as_the_vm_does() {
        let c = cells(&[E(Ent([1, 2])), I(-1), F(1.0), B(true), V(1.0, 2.0, 3.0)]);
        assert_eq!(c.len(), 7);
        assert_eq!(c[2], u64::MAX);
        assert_eq!(c[3], 0x3f80_0000);
        assert_eq!(c[5], 0x4000_0000_3f80_0000);
        assert_eq!(c[6], 0x4040_0000);
    }

    #[test]
    fn every_native_has_its_own_id_and_handler() {
        for (i, a) in ALL.iter().enumerate() {
            for b in &ALL[i + 1..] {
                assert!(a.id != b.id && a.at != b.at, "{} {}", a.name, b.name);
            }
        }
    }
}
