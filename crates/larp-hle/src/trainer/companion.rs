//! BRAVIce: the companion. Aim at anyone and press F2 (or hold LT (aim) and press d-pad up on a
//! pad): they join the player's group, follow, get in the car and fight beside the player, as
//! Lucia and Jason do; F2 on them again lets them go. F4 (LT + d-pad down) has them wait where
//! they are or follow again; holding LT + d-pad up (F2) 3 s, or Shift+F4, opens a menu at the top of the screen (dances, scenarios, the nearest pole or seat, the strip club's and the couple's scenes as tests); LT + d-pad left (Shift+F2) does what was chosen. (F5 to F10 are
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
    CREATE_ANIM_SCENE = 0x6E60C14FB1196778 @ 0x4BF3120;
    TASK_ENTER_ANIM_SCENE = 0xF9BD99BB3DCD64FD @ 0x44C4C90;
    IS_ANIM_SCENE_REGISTERED = 0x900CAA52D9109732 @ 0x4BF52F0;
    CAN_CREATE_ANIM_SCENE = 0xEE566962A01B2640 @ 0x4BF2660;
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
        tracing::info!(
            ?differ,
            "companion: natives differ from 1.0.2.1; not offered"
        );
        return;
    }
    BASE.store(base, Relaxed);
    // push rsi ; push rdi ; push rbx ; sub rsp, 30h
    const PROLOGUE: [u8; 7] = [0x56, 0x57, 0x53, 0x48, 0x83, 0xec, 0x30];
    // SAFETY: the handler's first whole instructions (compared by hook_entry); no title code
    // runs yet.
    match unsafe { larp_loader::callhook::hook_entry(base + PLAYER_PED_ID.at, &PROLOGUE, entered) }
    {
        Ok(()) => {
            READY.store(true, Relaxed);
            // SAFETY: as this function's.
            unsafe { install_recorder(base) };
            tracing::info!(
                natives = ALL.len(),
                "companion: hooked PLAYER_PED_ID (F2, F4)"
            );
        }
        Err(e) => tracing::warn!(error = %e, "companion: PLAYER_PED_ID could not be hooked"),
    }
}

// ---------------------------------------------------------------- recorder

/// How many calls of the game's own scripts each recorder writes to the log.
const RECORD: usize = 40;
static CREATE_SEEN: AtomicUsize = AtomicUsize::new(0);
static ENTER_SEEN: AtomicUsize = AtomicUsize::new(0);
static SCENARIO_SEEN: AtomicUsize = AtomicUsize::new(0);

/// The scenario natives as the game's scripts call them (the strip club's dancers): their cells.
unsafe extern "C" fn started_scenario(regs: *mut larp_loader::callhook::Regs) {
    record_scenario(regs, "TASK_START_SCENARIO_IN_PLACE_HASH", 8);
}

unsafe extern "C" fn nearest_scenario(regs: *mut larp_loader::callhook::Regs) {
    record_scenario(regs, "TASK_USE_NEAREST_SCENARIO_TO_COORD", 10);
}

fn record_scenario(regs: *mut larp_loader::callhook::Regs, which: &str, cells: usize) {
    if SCENARIO_SEEN.load(Relaxed) >= 3 * RECORD || BUSY.load(Relaxed) {
        return;
    }
    // SAFETY: the hook's registers.
    let Some(a) = (unsafe { record_args(regs, cells) }) else {
        return;
    };
    let n = SCENARIO_SEEN.fetch_add(1, Relaxed);
    tracing::info!(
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
unsafe extern "C" fn created_scene(regs: *mut larp_loader::callhook::Regs) {
    if CREATE_SEEN.load(Relaxed) >= RECORD || BUSY.load(Relaxed) {
        return;
    }
    // SAFETY: the hook's registers.
    let Some(a) = (unsafe { record_args(regs, 5) }) else {
        return;
    };
    let n = CREATE_SEEN.fetch_add(1, Relaxed);
    tracing::info!(
        n,
        args = format_args!("{a:x?}"),
        "companion: recorded CREATE_ANIM_SCENE (hash, flags, list, b, b)"
    );
}

/// `TASK_ENTER_ANIM_SCENE` as the game's scripts call it: the ped and the 0x48 bytes its
/// third cell points at (the parameters).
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
    tracing::info!(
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
    tracing::info!(
        in_place = ?p.err().map(|e| e.to_string()),
        nearest = ?q.err().map(|e| e.to_string()),
        "companion: scenario recorder (None: hooked)"
    );
    tracing::info!(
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
}

static ASKED: Mutex<Vec<Ask>> = Mutex::new(Vec::new());
/// Whether the tick has work: something asked, or a companion to keep.
static ACTIVE: AtomicBool = AtomicBool::new(false);
static HAS_COMPANION: AtomicBool = AtomicBool::new(false);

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

/// How long LT + d-pad up (or F2) is held to open the menu.
const MENU_HOLD_MS: u64 = 3_000;

/// The keys and pads (`pad`: the pads' buttons as `gameinput` names them), at each poll:
/// LT + d-pad up (F2) recruits or lets go when let go before 3 s and opens the menu when held
/// 3 s; LT + d-pad left (Shift+F2) does the item chosen; LT + d-pad down (F4) wait / follow;
/// Shift+F4 opens the menu too. In the menu: d-pad or arrows up and down move, A, d-pad right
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
    static HOLD_SINCE: AtomicU64 = AtomicU64::new(0);
    static HOLD_USED: AtomicBool = AtomicBool::new(false);
    let now_ms = millis();
    let key = |k: u8| keys.contains(&k);
    let shift = key(0x10) || key(0xa0) || key(0xa1);
    let lt = left_trigger;
    let bits = [
        // 0 recruit / menu (held), 1 do, 2 wait, 3 menu (keyboard)
        (lt && pad & UP != 0) || (key(0x71) && !shift),
        (lt && pad & LEFT != 0) || (key(0x71) && shift),
        (lt && pad & DOWN != 0) || (key(0x73) && !shift),
        key(0x73) && shift,
        // 4 up, 5 down, 6 choose, 7 leave (the menu's)
        pad & UP != 0 || key(0x26),
        pad & DOWN != 0 || key(0x28),
        pad & (A | RIGHT) != 0 || key(0x0d) || key(0x27),
        pad & (B_ | LEFT) != 0 || key(0x1b) || key(0x08) || key(0x25),
    ];
    let now: u64 = bits
        .iter()
        .enumerate()
        .fold(0, |n, (i, on)| n | (u64::from(*on) << i));
    let was = WAS.swap(now, Relaxed);
    let pressed = now & !was;
    let released = was & !now;
    let hit = |i: u32| pressed & (1 << i) != 0;

    let note_until = NOTE_UNTIL.load(Relaxed);
    if note_until != 0 && now_ms >= note_until && !MENU_OPEN.load(Relaxed) {
        NOTE_UNTIL.store(0, Relaxed);
        larp_gpu::overlay::hide_note();
    }

    if MENU_OPEN.load(Relaxed) {
        let n = items().len();
        let c = CURSOR.load(Relaxed);
        if hit(4) {
            CURSOR.store((c + n - 1) % n, Relaxed);
            draw_menu();
        } else if hit(5) {
            CURSOR.store((c + 1) % n, Relaxed);
            draw_menu();
        } else if hit(6) {
            close_menu(true);
        } else if hit(7) || hit(3) {
            close_menu(false);
        }
        return Taken {
            pad: DPAD | A | B_,
            keys: true,
        };
    }

    if hit(0) {
        HOLD_SINCE.store(now_ms, Relaxed);
        HOLD_USED.store(false, Relaxed);
    }
    if now & 1 != 0
        && !HOLD_USED.load(Relaxed)
        && now_ms.saturating_sub(HOLD_SINCE.load(Relaxed)) >= MENU_HOLD_MS
    {
        HOLD_USED.store(true, Relaxed);
        open_menu();
        // The held up is not a move.
        WAS.fetch_or(1 << 4, Relaxed);
    }
    if released & 1 != 0 && !HOLD_USED.load(Relaxed) {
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
    if !ACTIVE.load(Relaxed) {
        return;
    }
    // SAFETY: the hook's saved registers; rcx is the handler's context.
    let ctx = unsafe { (*regs).rcx } as *const Ctx;
    // SAFETY: the context the VM passed (argc < 0: asked for its id, not a call).
    if ctx.is_null() || unsafe { (*ctx).argc } < 0 {
        return;
    }
    if millis().saturating_sub(LAST_TICK.load(Relaxed)) < TICK.as_millis() as u64 {
        return;
    }
    if BUSY.swap(true, Relaxed) {
        return;
    }
    // (A panic must not unwind into the game's code.)
    let _ = std::panic::catch_unwind(|| {
        let thread = call(GET_ID_OF_THIS_THREAD, &[], 1)[0] as u32 as i32 as i64;
        if thread > 0 && elected(thread) {
            LAST_TICK.store(millis(), Relaxed);
            tick();
        }
    });
    BUSY.store(false, Relaxed);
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
        tracing::info!(chosen, "companion: script thread stopped; choosing another");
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
    tracing::info!(best, candidates = ?e.1, "companion: runs on game script thread");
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
    companion: Ent,
    group: Ent,
    waiting: bool,
    /// Whether the group took the companion (else a follow task leads them).
    in_group: bool,
    last_check: u64,
    anim: Option<Anim>,
    /// Doing a menu item (out of the group's lead; `keep` leaves her be).
    acting: bool,
}

static STATE: Mutex<State> = Mutex::new(State {
    companion: Ent([0, 0]),
    group: Ent([0, 0]),
    waiting: false,
    in_group: false,
    last_check: 0,
    anim: None,
    acting: false,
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
        }
    }
    keep(&mut s, me);
    late(&mut s, me);
    if s.anim.is_some() {
        anim_step(&mut s, me);
    }
    let has = s.companion.some();
    HAS_COMPANION.store(has, Relaxed);
    let more = !ASKED.lock().unwrap_or_else(|e| e.into_inner()).is_empty();
    ACTIVE.store(has || more || s.anim.is_some(), Relaxed);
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
        tracing::info!(?point, mine = ?coords(me), "companion: looking in front");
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
    tracing::info!(player, ?me, ?seen, ?found, "companion: aim");
    found
}

fn recruit_or_dismiss(s: &mut State, me: Ent) {
    let target = aimed(me);
    if s.companion.some() && (target.is_none() || target == Some(s.companion)) {
        dismiss(s);
        say("Companheira dispensada.", true);
        return;
    }
    let Some(t) = target else {
        say(
            "Mire em alguém (ou fique de frente, perto) e aperte F2 (ou LT + ↑).",
            false,
        );
        return;
    };
    if t == me || !yes(IS_ENTITY_A_PED, &[E(t)]) {
        say("Isso não é uma pessoa.", false);
        return;
    }
    if yes(IS_PED_DEAD_OR_DYING, &[E(t), B(true)]) {
        say("Essa pessoa está morta.", false);
        return;
    }
    if s.companion.some() {
        dismiss(s);
    }
    call(SET_ENTITY_AS_MISSION_ENTITY, &[E(t), B(true), B(true)], 0);
    s.companion = t;
    s.waiting = false;
    let member = join(s, me);
    let human = yes(IS_PED_HUMAN, &[E(t)]);
    tracing::info!(?t, member, human, "companion: recruited");
    say(
        if member {
            "Recrutada! Ela segue você. F4: esperar/seguir · Shift+F4: escolher interação · Shift+F2: fazer · F2 nela: dispensar."
        } else {
            "Recrutada (seguindo por tarefa: o grupo não aceitou)."
        },
        true,
    );
}

/// Puts the companion in the player's group (made if the player has none), friendly, able to
/// fight; a follow task if the group does not take them. Whether the group took them.
fn join(s: &mut State, me: Ent) -> bool {
    let t = s.companion;
    let mut group = ent(GET_PED_GROUP_INDEX, &[E(me)]);
    if !group.some() || !yes(DOES_GROUP_EXIST, &[E(group)]) {
        group = ent(CREATE_GROUP, &[I(0)]);
        call(SET_PED_AS_GROUP_LEADER, &[E(me), E(group), B(false)], 0);
        tracing::info!(?group, "companion: made a group for the player");
    }
    s.group = group;
    call(SET_PED_AS_GROUP_MEMBER, &[E(t), E(group)], 0);
    call(
        SET_PED_CAN_TELEPORT_TO_GROUP_LEADER,
        &[E(t), E(group), B(true)],
        0,
    );
    call(SET_GROUP_SEPARATION_RANGE, &[E(group), F(999.0)], 0);
    let rel = call(GET_PED_RELATIONSHIP_GROUP_HASH, &[E(me)], 1)[0] as u32;
    call(
        SET_PED_RELATIONSHIP_GROUP_HASH,
        &[E(t), I(i64::from(rel))],
        0,
    );
    call(SET_PED_COMBAT_ABILITY, &[E(t), I(2)], 0);
    call(SET_PED_KEEP_TASK, &[E(t), B(true)], 0);
    let member = yes(IS_PED_GROUP_MEMBER, &[E(t), E(group), B(false)]);
    s.in_group = member;
    if !member {
        follow_task(t, me);
    }
    member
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

fn dismiss(s: &mut State) {
    let mut t = s.companion;
    if yes(DOES_ENTITY_EXIST, &[E(t)]) {
        call(REMOVE_PED_FROM_GROUP, &[E(t)], 0);
        call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
        call(SET_PED_KEEP_TASK, &[E(t), B(false)], 0);
        call(SET_PED_AS_NO_LONGER_NEEDED, &[P((&raw mut t).cast())], 0);
    }
    s.companion = Ent::default();
    s.waiting = false;
    s.anim = None;
}

fn wait_or_follow(s: &mut State, me: Ent) {
    let t = s.companion;
    if !t.some() {
        say(
            "Você não tem companheira (mire em alguém e aperte F2).",
            false,
        );
        return;
    }
    if s.waiting {
        s.waiting = false;
        call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
        join(s, me);
        say("Ela volta a seguir você.", true);
    } else {
        s.waiting = true;
        call(REMOVE_PED_FROM_GROUP, &[E(t)], 0);
        call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
        call(TASK_STAND_STILL, &[E(t), I(-1)], 0);
        say("Ela espera aqui (F4 de novo: seguir).", true);
    }
}

/// Every 2 s: the companion still there and alive, still in the group (unless waiting).
fn keep(s: &mut State, me: Ent) {
    let t = s.companion;
    if !t.some() || millis().saturating_sub(s.last_check) < 2_000 {
        return;
    }
    s.last_check = millis();
    if !yes(DOES_ENTITY_EXIST, &[E(t)]) {
        s.companion = Ent::default();
        s.anim = None;
        say("A companheira sumiu.", false);
        return;
    }
    if yes(IS_PED_DEAD_OR_DYING, &[E(t), B(true)]) {
        dismiss(s);
        say("A companheira morreu.", false);
        return;
    }
    if s.in_group
        && !s.waiting
        && !s.acting
        && s.anim.is_none()
        && LATE_REJOIN.load(Relaxed) == 0
        && !yes(IS_PED_GROUP_MEMBER, &[E(t), E(s.group), B(false)])
    {
        tracing::info!("companion: left the group; joining again");
        join(s, me);
    }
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

/// What a menu item has the companion do.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Act {
    /// Stop what she does and follow again.
    Stop,
    /// Use the nearest place the game has for something (a stripper pole, a stage, a bar
    /// stool, a bench…): `TASK_USE_NEAREST_SCENARIO_TO_COORD`.
    Nearest,
    /// A scenario where she stands: `TASK_START_SCENARIO_IN_PLACE_HASH` with the name's joaat.
    Scenario(&'static str),
    /// A scenario by its hash (one copied from another ped).
    Hash(u32),
    /// Read the scenario the ped aimed at is using, keep it in the menu, and do it.
    Copy,
    /// An anim scene of the game's, by its whole name (a test: made with `CREATE_ANIM_SCENE`).
    Scene(&'static str),
    /// One of Lucia and Jason's interactions, by the name's tail (a test, as [`Act::Scene`]).
    Couple(&'static str),
}

/// The menu (LT + d-pad up held 3 s, or Shift+F4): what LT + d-pad left (Shift+F2) does.
const MENU: &[(&str, Act)] = &[
    ("Parar e voltar a seguir", Act::Stop),
    (
        "COPIAR: mire num NPC fazendo algo (dançando, flexões…) e aperte",
        Act::Copy,
    ),
    ("Dançar no poste / usar o lugar mais próximo", Act::Nearest),
    // Ped scenarios (names as the game's files have them).
    ("Festejar / dançar", Act::Scenario("WORLD_HUMAN_PARTYING")),
    (
        "Pose sensual",
        Act::Scenario("WORLD_HUMAN_PROSTITUTE_HIGH_CLASS"),
    ),
    (
        "Pose sensual 2",
        Act::Scenario("WORLD_HUMAN_PROSTITUTE_LOW_CLASS"),
    ),
    (
        "Assistir show de strip",
        Act::Scenario("WORLD_HUMAN_STRIP_WATCH_STAND"),
    ),
    ("Torcer / comemorar", Act::Scenario("WORLD_HUMAN_CHEERING")),
    ("Beber", Act::Scenario("WORLD_HUMAN_DRINKING")),
    ("Fumar", Act::Scenario("WORLD_HUMAN_SMOKING")),
    ("Encostar", Act::Scenario("WORLD_HUMAN_LEANING")),
    (
        "Mexer no celular",
        Act::Scenario("WORLD_HUMAN_STAND_MOBILE"),
    ),
    ("Tirar foto", Act::Scenario("WORLD_HUMAN_TOURIST_MOBILE")),
    (
        "Mostrar os músculos",
        Act::Scenario("WORLD_HUMAN_MUSCLE_FLEX"),
    ),
    ("Ioga", Act::Scenario("WORLD_HUMAN_YOGA")),
    ("Tomar sol", Act::Scenario("WORLD_HUMAN_SUNBATHE")),
    (
        "Tomar sol de costas",
        Act::Scenario("WORLD_HUMAN_SUNBATHE_BACK"),
    ),
    ("Flexões", Act::Scenario("WORLD_HUMAN_PUSH_UPS")),
    ("Abdominais", Act::Scenario("WORLD_HUMAN_SIT_UPS")),
    ("Tocar música", Act::Scenario("WORLD_HUMAN_MUSICIAN")),
    (
        "Ficar de bobeira",
        Act::Scenario("WORLD_HUMAN_HANG_OUT_STREET"),
    ),
    (
        "Sentar nos degraus",
        Act::Scenario("WORLD_HUMAN_SEAT_STEPS"),
    ),
    ("Bêbado", Act::Scenario("WORLD_HUMAN_STUPOR")),
    // The strip club's scenes (tests).
    (
        "Ela faz dança particular p/ você (jogando de Lucia) [teste]",
        Act::Scene("scripted@businesses@strip_club@joh@club_joh_vip_player_private_dance@lucia"),
    ),
    (
        "Ela faz dança particular p/ você (jogando de Jason) [teste]",
        Act::Scene("scripted@businesses@strip_club@joh@club_joh_vip_player_private_dance@jason"),
    ),
    (
        "Ela oferece dança particular (bar) [teste]",
        Act::Scene(
            "scripted@businesses@strip_club@joh@club_joh_dancer_solicit_private_dance_bar@lucia",
        ),
    ),
    (
        "Dança no poste VIP [teste]",
        Act::Scene("scripted@businesses@strip_club@joh@club_joh_vip_pole_dancer@low_a"),
    ),
    (
        "Dança no poste VIP 2 [teste]",
        Act::Scene("scripted@businesses@strip_club@joh@club_joh_vip_pole_dancer@high_b"),
    ),
    (
        "Dança no chão [teste]",
        Act::Scene("scripted@businesses@strip_club@joh@floor_dancers@floor"),
    ),
    (
        "Dança na gaiola [teste]",
        Act::Scene("scripted@businesses@strip_club@delights@cage_dancers@dancer_a"),
    ),
    (
        "Abraço do respawn [teste]",
        Act::Scene(
            "scripted@respawns@player@paired@stand_hug@rsp_openworld_paired_respawn_stand_hug",
        ),
    ),
    // Lucia and Jason's own (tests).
    (
        "Beijo carinhoso [teste]",
        Act::Couple("kissing@tender_kiss"),
    ),
    (
        "Beijo rápido [teste]",
        Act::Couple("kissing@tender_kiss_oneshot"),
    ),
    (
        "Beijo apaixonado [teste]",
        Act::Couple("kissing@passionate_kiss"),
    ),
    (
        "Beijo abraçados [teste]",
        Act::Couple("hold@kissing@passionate_kiss@var01"),
    ),
    (
        "Abraço brincalhão [teste]",
        Act::Couple("playful_hugging@var01"),
    ),
    (
        "Abraço de apoio [teste]",
        Act::Couple("supportive_hug@var01"),
    ),
    ("Abraçados [teste]", Act::Couple("hold@hugging@var01")),
    ("Brincadeira [teste]", Act::Couple("playful@var01")),
    ("Toque de punho [teste]", Act::Couple("paired_fist_bump")),
    ("Comemorar juntos [teste]", Act::Couple("celebrate@var01")),
    ("Brinde [teste]", Act::Couple("cheers_drink")),
    ("Dança sensual [teste]", Act::Couple("dance_sexy@var01")),
];

/// The item LT + d-pad left does (index in [`MENU`]).
static PICKED: AtomicUsize = AtomicUsize::new(1);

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
fn begin_acting(s: &mut State) {
    let t = s.companion;
    s.acting = true;
    calm(t, true);
    call(REMOVE_PED_FROM_GROUP, &[E(t)], 0);
    call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
}

fn stop_acting(s: &mut State, me: Ent) {
    let t = s.companion;
    s.acting = false;
    s.anim = None;
    LATE_REJOIN.store(0, Relaxed);
    call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
    calm(t, false);
    rejoin(s, me);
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

/// Keeps `hash` (once) and writes the file; its number among the copied (from 1).
fn keep_copied(hash: u32) -> usize {
    let mut list = copied();
    let n = match list.iter().position(|h| *h == hash) {
        Some(i) => i + 1,
        None => {
            list.push(hash);
            list.len()
        }
    };
    if let Some(f) = copied_file() {
        let text: String = list.iter().map(|h| format!("{h:08x}\n")).collect();
        if let Err(e) = std::fs::write(&f, text) {
            tracing::warn!(error = %e, "companion: copied scenarios not saved");
        }
    }
    *COPIED.lock().unwrap_or_else(|e| e.into_inner()) = Some(list);
    n
}

/// The menu: the fixed items, then the copied ones.
fn items() -> Vec<(String, Act)> {
    let mut v: Vec<(String, Act)> = MENU.iter().map(|(l, a)| ((*l).to_owned(), *a)).collect();
    for (i, h) in copied().into_iter().enumerate() {
        v.push((format!("Copiada {} ({h:08x})", i + 1), Act::Hash(h)));
    }
    v
}

fn label_of(act: Act) -> String {
    items()
        .into_iter()
        .find(|(_, a)| *a == act)
        .map(|(l, _)| l)
        .unwrap_or_else(|| format!("{act:?}"))
}

fn start_anim(s: &mut State, me: Ent) {
    let t = s.companion;
    if !t.some() {
        say(
            "Você não tem companheira (mire em alguém e aperte LT+↑ / F2).",
            false,
        );
        return;
    }
    let all = items();
    let i = PICKED.load(Relaxed).min(all.len() - 1);
    let (label, mut act) = all[i].clone();
    if act == Act::Stop {
        stop_acting(s, me);
        say("Ela volta a seguir você.", true);
        return;
    }
    if act == Act::Copy {
        let Some(other) = aimed(me).filter(|p| *p != t) else {
            say(
                "Mire num NPC que esteja fazendo algo e aperte de novo.",
                false,
            );
            return;
        };
        let using = yes(IS_PED_USING_ANY_SCENARIO, &[E(other), B(false)]);
        let hash = call(GET_SCENARIO_TYPE_OF_POINT_PED_IS_USING, &[E(other)], 1)[0] as u32;
        tracing::info!(using, hash = format_args!("{hash:08x}"), "companion: copy");
        if hash == 0 {
            say(
                "Esse NPC não está usando um cenário do jogo (não dá para copiar).",
                false,
            );
            return;
        }
        let n = keep_copied(hash);
        say(&format!("Copiada {n} ({hash:08x}) guardada no menu."), true);
        act = Act::Hash(hash);
    }
    if !yes(IS_PED_HUMAN, &[E(t)]) {
        say("Só com pessoas.", false);
        return;
    }
    begin_acting(s);
    let mut hash = 0;
    match act {
        Act::Nearest => {
            let (x, y, z) = coords(t);
            call(
                TASK_USE_NEAREST_SCENARIO_TO_COORD,
                &[
                    E(t),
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
        Act::Scenario(_) | Act::Hash(_) => {
            hash = match act {
                Act::Scenario(name) => joaat(name),
                Act::Hash(h) => h,
                _ => 0,
            };
            let valid = yes(IS_SCENARIO_ASSET_VALID, &[I(i64::from(hash))]);
            let request = call(
                REQUEST_SCENARIO_TYPE_FOR_PED,
                &[E(t), I(i64::from(hash)), I(0), I(0)],
                1,
            )[0];
            tracing::info!(
                hash = format_args!("{hash:08x}"),
                valid,
                request,
                "companion: scenario asked"
            );
        }
        Act::Scene(_) | Act::Couple(_) => {
            if distance(t, me) > 1.2 {
                call(
                    TASK_GO_TO_ENTITY,
                    &[E(t), E(me), I(4_000), F(0.7), F(1.0)],
                    0,
                );
            }
        }
        Act::Stop | Act::Copy => {}
    }
    tracing::info!(label, ?act, "companion: act");
    say(&format!("{label}…"), true);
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
    tracing::info!(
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
    match a.act {
        Act::Scenario(_) | Act::Hash(_) if !a.started => {
            // Its assets first (up to 4 s), then the task.
            let loaded = yes(HAS_SCENARIO_TYPE_LOADED, &[I(i64::from(a.hash)), B(false)]);
            if !loaded && age < 4_000 {
                return;
            }
            tracing::info!(loaded, "companion: scenario loaded?");
            call(
                TASK_START_SCENARIO_IN_PLACE_HASH,
                &[
                    E(t),
                    I(i64::from(a.hash)),
                    I(0),
                    B(true),
                    I(0),
                    F(-1.0),
                    B(false),
                ],
                0,
            );
            a.started = true;
            a.since = millis();
            s.anim = Some(a);
        }
        Act::Nearest | Act::Scenario(_) | Act::Hash(_) => {
            // Whether the game took it shows after a moment.
            if age < 2_500 {
                return;
            }
            s.anim = None;
            let using = yes(IS_PED_USING_ANY_SCENARIO, &[E(t), B(false)]);
            tracing::info!(label, using, "companion: scenario taken?");
            if using {
                say(&format!("{label} ✓ (\"Parar\" ou LT+↓ para voltar)"), true);
            } else {
                say(
                    &format!("O jogo não aceitou \"{label}\" aqui (veja no log \"companion\")."),
                    false,
                );
                stop_acting(s, me);
            }
        }
        Act::Scene(name) => {
            if age < 1_200 && distance(t, me) > 1.2 {
                return;
            }
            s.anim = None;
            if make_scene(name) != 0 {
                say(
                    &format!("Cena \"{label}\" criada (teste: veja se toca)."),
                    true,
                );
                LATE_REJOIN.store(millis() + 12_000, Relaxed);
            } else {
                say(&format!("O jogo não tem a cena \"{label}\"."), false);
                stop_acting(s, me);
            }
        }
        Act::Couple(tail) => {
            if age < 1_200 && distance(t, me) > 1.2 {
                return;
            }
            s.anim = None;
            let male = yes(IS_PED_MALE, &[E(t)]);
            if couple_names(tail, male).iter().any(|n| make_scene(n) != 0) {
                say(
                    &format!("Cena \"{label}\" criada (teste: veja se toca)."),
                    true,
                );
                LATE_REJOIN.store(millis() + 12_000, Relaxed);
            } else {
                say(&format!("O jogo não tem a cena \"{label}\"."), false);
                stop_acting(s, me);
            }
        }
        Act::Stop | Act::Copy => s.anim = None,
    }
}

// ---------------------------------------------------------------- the menu on screen

static MENU_OPEN: AtomicBool = AtomicBool::new(false);
static CURSOR: AtomicUsize = AtomicUsize::new(1);
/// When the note shown at the top goes away (ms; 0: none shows).
static NOTE_UNTIL: AtomicU64 = AtomicU64::new(0);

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
    let menu = items();
    let cursor = CURSOR.load(Relaxed).min(menu.len() - 1);
    let picked = PICKED.load(Relaxed);
    let first = cursor
        .saturating_sub(ROWS / 2)
        .min(menu.len().saturating_sub(ROWS));
    let mut rows = vec![text_row(
        Band::Title,
        1,
        "Companheira · o que LT+← faz",
        Tone::Heading,
    )];
    for (i, (label, _)) in menu.iter().enumerate().skip(first).take(ROWS) {
        let mark = if i == picked { "● " } else { "  " };
        let band = if i == cursor {
            Band::Selected
        } else {
            Band::Plain
        };
        let tone = if label.ends_with("[teste]") {
            Tone::Dim
        } else {
            Tone::Text
        };
        rows.push(text_row(band, 1, &format!("{mark}{label}"), tone));
    }
    rows.push(text_row(Band::Rule, 0, "", Tone::Dim));
    rows.push(text_row(
        Band::Plain,
        1,
        &format!(
            "{} de {} · ↑↓ mover · A/→ escolher · B/← sair",
            cursor + 1,
            menu.len()
        ),
        Tone::Dim,
    ));
    larp_gpu::overlay::show_note(Panel { columns: 52, rows }.fit(52));
}

fn open_menu() {
    MENU_OPEN.store(true, Relaxed);
    CURSOR.store(PICKED.load(Relaxed), Relaxed);
    NOTE_UNTIL.store(0, Relaxed);
    draw_menu();
}

fn close_menu(chosen: bool) {
    MENU_OPEN.store(false, Relaxed);
    if chosen {
        let menu = items();
        let i = CURSOR.load(Relaxed).min(menu.len() - 1);
        PICKED.store(i, Relaxed);
        note(&format!("LT+← agora: {}", menu[i].0));
    } else {
        larp_gpu::overlay::hide_note();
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
