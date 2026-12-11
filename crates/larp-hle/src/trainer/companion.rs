//! BRAVIce: the companion. Aim at anyone and press F2 (or hold LT (aim) and press d-pad up on a
//! pad): they join the player's group, follow, get in the car and fight beside the player, as
//! Lucia and Jason do; F2 on them again lets them go. F4 (LT + d-pad down) has them wait where
//! they are or follow again; Shift+F2 (LT + d-pad left) a kiss, Shift+F4 (LT + d-pad right) a hug. (F5 to F10 are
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
//! The kiss and hug play the clips of Jason and Lucia's own interactions
//! (`gameplay@locomotion@…@relationship@with_…@kissing@tender_kiss`, by gender). The clip names
//! inside those dictionaries are not known: the first kiss tries likely names until the game
//! says one plays (`IS_ENTITY_PLAYING_ANIM`), and the log keeps what was tried.

use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicI64, AtomicU64, AtomicUsize, Ordering::Relaxed};
use std::time::Duration;

use super::game::read;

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
            tracing::info!(
                natives = ALL.len(),
                "companion: hooked PLAYER_PED_ID (F2, F4)"
            );
        }
        Err(e) => tracing::warn!(error = %e, "companion: PLAYER_PED_ID could not be hooked"),
    }
}

// ---------------------------------------------------------------- requests

/// What the keys ask.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Ask {
    /// Recruit the one aimed at, or let the companion go if aimed at them (or at nobody).
    Recruit,
    /// Wait here / follow again.
    Wait,
    Kiss,
    Hug,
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

/// F2, Shift+F2, Shift+F4 and F4 on the keyboard, and LT + d-pad on a pad (`pad`: the pads' buttons as
/// `gameinput` names them). Edges only. True when a pad's d-pad was taken (the title should not
/// get it this time).
pub fn input(keys: &[u8], pad: u32, left_trigger: bool) -> bool {
    const UP: u32 = 0x40;
    const DOWN: u32 = 0x80;
    const LEFT: u32 = 0x100;
    const RIGHT: u32 = 0x200;
    static KEYS_WAS: AtomicU64 = AtomicU64::new(0);
    static PAD_WAS: AtomicU64 = AtomicU64::new(0);
    let mut now = 0u64;
    // Bits as the pad's: recruit, kiss, hug, wait. F2 / Shift+F2 / Shift+F4 / F4.
    let shift = keys.iter().any(|k| matches!(k, 0x10 | 0xa0 | 0xa1));
    let (f2, f4) = (keys.contains(&0x71), keys.contains(&0x73));
    for (i, on) in [f2 && !shift, f2 && shift, f4 && shift, f4 && !shift]
        .into_iter()
        .enumerate()
    {
        if on {
            now |= 1 << i;
        }
    }
    let chord = left_trigger;
    let mut pad_now = 0u64;
    if chord {
        for (i, bit) in [UP, LEFT, RIGHT, DOWN].into_iter().enumerate() {
            if pad & bit != 0 {
                pad_now |= 1 << i;
            }
        }
    }
    let pressed =
        (now & !KEYS_WAS.swap(now, Relaxed)) | (pad_now & !PAD_WAS.swap(pad_now, Relaxed));
    for (i, a) in [Ask::Recruit, Ask::Kiss, Ask::Hug, Ask::Wait]
        .into_iter()
        .enumerate()
    {
        if pressed & 1 << i != 0 {
            ask(a);
        }
    }
    pad_now != 0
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
    kind: Ask,
    /// The step: 0 turning to each other, 1 loading, 2 trying clips.
    step: u8,
    since: u64,
    /// The candidate tried last (index into [`candidates`] × 2 argument orders).
    tried: usize,
}

struct State {
    companion: Ent,
    group: Ent,
    waiting: bool,
    /// Whether the group took the companion (else a follow task leads them).
    in_group: bool,
    last_check: u64,
    anim: Option<Anim>,
}

static STATE: Mutex<State> = Mutex::new(State {
    companion: Ent([0, 0]),
    group: Ent([0, 0]),
    waiting: false,
    in_group: false,
    last_check: 0,
    anim: None,
});

/// Clip names tried in a dictionary, likelier first.
const CLIPS: &[&str] = &[
    "base",
    "action",
    "idle",
    "enter",
    "intro",
    "loop",
    "outro",
    "exit",
    "kiss",
    "hug",
    "tender_kiss",
    "passionate_kiss",
    "playful_hugging",
    "var01",
    "var_01",
    "player",
    "partner",
    "male",
    "female",
    "jason",
    "lucia",
    "ped_a",
    "ped_b",
    "a",
    "b",
    "oneshot",
    "main",
    "full",
    "idle_a",
    "base_a",
    "enter_a",
    "clip",
];

/// The clip found for each animation (kiss, hug): its name and argument order.
static FOUND: Mutex<[Option<(String, usize)>; 2]> = Mutex::new([None, None]);

fn say(text: &str, ok: bool) {
    super::game::say_pub(text, ok);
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
            Ask::Kiss | Ask::Hug => start_anim(&mut s, me, a),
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
            "Recrutada! Ela segue você. F4: esperar/seguir · Shift+F2: beijo · Shift+F4: abraço · F2 nela: dispensar."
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

/// The dictionary of `kind` for a ped of that gender: Jason's clips for men, Lucia's for women.
fn dictionary(kind: Ask, male: bool) -> u32 {
    let who = if male {
        "male_character@interactions@jason@relationship@with_lucia"
    } else {
        "female_character@interactions@lucia@relationship@with_jason"
    };
    let what = if kind == Ask::Kiss {
        "kissing@tender_kiss"
    } else {
        "playful_hugging@var01"
    };
    joaat(&format!("gameplay@locomotion@{who}@{what}"))
}

fn slot(kind: Ask) -> usize {
    usize::from(kind != Ask::Kiss)
}

/// Clip names read from the game's memory once the dictionary loaded (kiss, hug), and whether
/// the read is 0 not started, 1 running, 2 done.
static DISCOVERED: Mutex<[Vec<String>; 2]> = Mutex::new([Vec::new(), Vec::new()]);
static SCANNED: [std::sync::atomic::AtomicU8; 2] = [
    std::sync::atomic::AtomicU8::new(0),
    std::sync::atomic::AtomicU8::new(0),
];

/// The names tried for `kind`: those read from memory first, then [`CLIPS`].
fn candidates(kind: Ask) -> Vec<String> {
    let mut out = DISCOVERED.lock().unwrap_or_else(|e| e.into_inner())[slot(kind)].clone();
    for c in CLIPS {
        if !out.iter().any(|o| o == c) {
            out.push((*c).to_owned());
        }
    }
    out
}

/// Reads, on a thread of its own, the game's memory for the loaded dictionary of `kind` (its
/// name's text) and takes the names near it that end `.anim` or `.clip` (what a clip dictionary
/// names its clips by): the file name without folder or extension. Logs the texts it saw there.
fn scan(kind: Ask) {
    let i = slot(kind);
    if SCANNED[i].swap(1, Relaxed) != 0 {
        return;
    }
    let needle: &'static [u8] = if kind == Ask::Kiss {
        b"@kissing@tender_kiss"
    } else {
        b"@playful_hugging@var01"
    };
    std::thread::spawn(move || {
        let started = std::time::Instant::now();
        let (hits, texts, names, scanned) = scan_memory(needle);
        tracing::info!(
            kind = ?kind,
            hits,
            scanned_mb = scanned >> 20,
            ms = started.elapsed().as_millis() as u64,
            ?names,
            ?texts,
            "companion: clip names read from memory"
        );
        DISCOVERED.lock().unwrap_or_else(|e| e.into_inner())[i] = names;
        SCANNED[i].store(2, Relaxed);
    });
}

/// The hits of `needle` in our committed, readable, non-image memory; the texts around them that
/// look like animation names; the clip names taken from those; bytes read.
fn scan_memory(needle: &[u8]) -> (usize, Vec<String>, Vec<String>, u64) {
    use windows_sys::Win32::System::Memory::{
        MEM_COMMIT, MEM_IMAGE, MEMORY_BASIC_INFORMATION, PAGE_GUARD, PAGE_NOACCESS, VirtualQuery,
    };
    const CHUNK: usize = 8 << 20;
    const LIMIT: u64 = 48 << 30;
    let mut at = 0x1_0000usize;
    let mut scanned = 0u64;
    let mut hits = Vec::new();
    while at < 0x7fff_ffff_0000 && scanned < LIMIT && hits.len() < 64 {
        // SAFETY: a plain query of our own address space into a local of the right size.
        let mut m: MEMORY_BASIC_INFORMATION = unsafe { std::mem::zeroed() };
        let got = unsafe {
            VirtualQuery(
                at as *const _,
                &mut m,
                std::mem::size_of::<MEMORY_BASIC_INFORMATION>(),
            )
        };
        if got == 0 {
            break;
        }
        let start = m.BaseAddress as usize;
        let size = m.RegionSize;
        let next = start.saturating_add(size).max(at + 0x1000);
        let readable = m.State == MEM_COMMIT
            && m.Type != MEM_IMAGE
            && m.Protect & (PAGE_GUARD | PAGE_NOACCESS) == 0
            && m.Protect != 0;
        if readable && size <= 4 << 30 {
            let mut off = 0usize;
            while off < size {
                let n = CHUNK.min(size - off) + if off + CHUNK < size { 64 } else { 0 };
                let n = n.min(size - off);
                if let Some(buf) = read(start + off, n) {
                    scanned += n as u64;
                    let mut k = 0;
                    while let Some(p) = buf[k..].iter().position(|&b| b == needle[0]) {
                        let p = k + p;
                        if buf[p..].starts_with(needle) {
                            hits.push(start + off + p);
                        }
                        k = p + 1;
                        if k + needle.len() > buf.len() {
                            break;
                        }
                    }
                }
                off += CHUNK;
            }
        }
        at = next;
    }
    let mut texts: Vec<String> = Vec::new();
    let mut names: Vec<String> = Vec::new();
    for &h in &hits {
        let from = h.saturating_sub(32 << 10);
        let Some(buf) = read(from, 128 << 10).or_else(|| read(h, 64 << 10)) else {
            continue;
        };
        for run in buf
            .split(|b| !(0x20..0x7f).contains(b))
            .filter(|r| r.len() >= 4)
        {
            let t = String::from_utf8_lossy(run).into_owned();
            let lower = t.to_ascii_lowercase();
            let interesting =
                lower.contains(".anim") || lower.contains(".clip") || lower.contains("pack:");
            if interesting && texts.len() < 300 && !texts.contains(&t) {
                texts.push(t.clone());
            }
            for ext in [".anim", ".clip"] {
                if let Some(end) = lower.find(ext) {
                    let stem = &lower[..end];
                    let stem = stem.rsplit(['/', '\\', ':']).next().unwrap_or(stem);
                    if stem.len() >= 2 && !names.iter().any(|n| n == stem) {
                        names.push(stem.to_owned());
                    }
                }
            }
        }
    }
    (hits.len(), texts, names, scanned)
}

fn start_anim(s: &mut State, me: Ent, kind: Ask) {
    let t = s.companion;
    if !t.some() {
        say(
            "Você não tem companheira (mire em alguém e aperte F2).",
            false,
        );
        return;
    }
    if !yes(IS_PED_HUMAN, &[E(t)]) {
        say("Só com pessoas.", false);
        return;
    }
    if s.anim.is_some() {
        return;
    }
    let d = distance(t, me);
    if d > 6.0 {
        say(&format!("Chegue mais perto dela ({d:.0} m)."), false);
        return;
    }
    call(CLEAR_PED_TASKS, &[E(t), B(false), B(false)], 0);
    if d > 1.2 {
        call(
            TASK_GO_TO_ENTITY,
            &[E(t), E(me), I(4_000), F(0.7), F(1.0)],
            0,
        );
    }
    call(
        TASK_TURN_PED_TO_FACE_ENTITY,
        &[E(me), E(t), I(1_500), F(0.0), F(0.0), F(0.0)],
        0,
    );
    s.anim = Some(Anim {
        kind,
        step: 0,
        since: millis(),
        tried: 0,
    });
    if FOUND.lock().unwrap_or_else(|e| e.into_inner())[slot(kind)].is_none() {
        say(
            "Preparando… (a primeira vez procura a animação, pode levar uns segundos)",
            true,
        );
    }
}

/// Plays `clip` of `dict` on `ped` (`order` 0: dictionary first; 1: clip first).
fn play(ped: Ent, dict: u32, clip: &str, order: usize) -> bool {
    let clip = joaat(clip);
    let (p0, p1) = if order == 0 {
        (dict, clip)
    } else {
        (clip, dict)
    };
    let node = call(
        CREATE_ANIM_CLIP_NODE_FROM_DICTIONARY,
        &[I(i64::from(p0)), I(i64::from(p1)), B(false)],
        1,
    )[0];
    if node == 0 {
        return false;
    }
    call(PLAY_ENTITY_SCRIPTED_ANIM, &[E(ped), I(node as i64)], 0);
    true
}

fn playing(ped: Ent, dict: u32, clip: &str) -> bool {
    yes(
        IS_ENTITY_PLAYING_ANIM,
        &[E(ped), I(i64::from(dict)), I(i64::from(joaat(clip))), I(3)],
    )
}

fn anim_step(s: &mut State, me: Ent) {
    let t = s.companion;
    let Some(mut a) = s.anim else { return };
    let name = if a.kind == Ask::Kiss {
        "beijo"
    } else {
        "abraço"
    };
    let her_male = yes(IS_PED_MALE, &[E(t)]);
    let my_male = yes(IS_PED_MALE, &[E(me)]);
    let (hers, mine) = (dictionary(a.kind, her_male), dictionary(a.kind, my_male));
    let age = millis().saturating_sub(a.since);
    match a.step {
        0 => {
            if age < 1_200 && distance(t, me) > 1.2 {
                return;
            }
            call(
                TASK_TURN_PED_TO_FACE_ENTITY,
                &[E(t), E(me), I(1_000), F(0.0), F(0.0), F(0.0)],
                0,
            );
            call(REQUEST_ANIM_DICT, &[I(i64::from(hers))], 0);
            call(REQUEST_ANIM_DICT, &[I(i64::from(mine))], 0);
            a.step = 1;
            a.since = millis();
        }
        1 => {
            let loaded = yes(HAS_ANIM_DICT_LOADED, &[I(i64::from(hers))])
                && yes(HAS_ANIM_DICT_LOADED, &[I(i64::from(mine))]);
            if !loaded {
                if age > 5_000 {
                    tracing::info!(hers, mine, "companion: animation dictionaries did not load");
                    say(&format!("A animação de {name} não carregou."), false);
                    s.anim = None;
                    rejoin(s, me);
                    return;
                }
                return;
            }
            // The dictionary is in memory now: read its clip names (once), up to 30 s.
            scan(a.kind);
            if SCANNED[slot(a.kind)].load(Relaxed) != 2 && age < 30_000 {
                s.anim = Some(a);
                return;
            }
            a.step = 2;
            a.since = 0;
        }
        _ => {
            let known = FOUND.lock().unwrap_or_else(|e| e.into_inner())[slot(a.kind)].clone();
            if let Some((clip, order)) = known {
                play(t, hers, &clip, order);
                play(me, mine, &clip, order);
                tracing::info!(clip, order, "companion: played");
                say(&format!("Um {name}! ❤"), true);
                s.anim = None;
                // Back to following once it has played.
                LATE_REJOIN.store(millis() + 6_000, Relaxed);
                return;
            }
            let list = candidates(a.kind);
            if a.since != 0 {
                if millis().saturating_sub(a.since) < 350 {
                    s.anim = Some(a);
                    return;
                }
                let (clip, order) = (&list[a.tried / 2], a.tried % 2);
                if playing(t, hers, clip) {
                    tracing::info!(clip, order, "companion: clip found");
                    FOUND.lock().unwrap_or_else(|e| e.into_inner())[slot(a.kind)] =
                        Some((clip.clone(), order));
                    play(me, mine, clip, order);
                    say(&format!("Um {name}! ❤ (animação encontrada: {clip})"), true);
                    s.anim = None;
                    LATE_REJOIN.store(millis() + 6_000, Relaxed);
                    return;
                }
                tracing::info!(clip, order, "companion: clip not playing");
                a.tried += 1;
            }
            if a.tried >= list.len() * 2 {
                say(
                    &format!("Não achei a animação de {name} (veja no log \"companion\")."),
                    false,
                );
                s.anim = None;
                rejoin(s, me);
                return;
            }
            let made = play(t, hers, &list[a.tried / 2], a.tried % 2);
            if !made {
                tracing::info!(clip = list[a.tried / 2], "companion: no clip node made");
            }
            a.since = millis();
        }
    }
    s.anim = Some(a);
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
