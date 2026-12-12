//! The F11 trainer's window: painted on the processor in BRAVIce's look (the F1 menu's
//! `settings::look` toolkit), shown by the overlay as a window the user moves with the mouse
//! (`larp_gpu::overlay::show_window`: moving copies the same picture elsewhere, nothing is
//! painted again). It is painted again only when what it shows changes (a click, the hovered
//! item, a typed letter, the game's answer).
//!
//! Input is read on gameinput's poll ([`poll`]): F11 opens and closes it; while it is open the
//! title gets no keys or pads, the mouse is let go (`settings::is_open` says so to the mouse
//! code), the cursor's place and the left button are read from Windows, typed letters go to the
//! vehicle search, and the wheel ([`wheel`], from the window's messages) scrolls the list.

use std::sync::atomic::{AtomicBool, AtomicI32, Ordering::Relaxed};
use std::sync::{Arc, Mutex};

use super::game::{self, Action, Model};
use crate::settings::look::{
    BODY_FACE, CYAN, Canvas, DIM, Font, INK, IVORY, LILAC, PINK, PLUM_BL, PLUM_BR, PLUM_TL,
    PLUM_TR, Rgb, TITLE_FACE, WHITE, mix_rgb,
};

/// The window's size in its own units (pixels at a 1080-line output).
const W: f32 = 640.0;
const H: f32 = 760.0;
const PAD: f32 = 24.0;
/// The list's rows.
const ROW_H: f32 = 40.0;
const LIST_TOP: f32 = 268.0;
const LIST_ROWS: usize = 9;

const F11: u8 = 0x7A;
/// The most cash one click adds.
const MAX_CASH: i64 = 999_999_999;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Tab {
    Player,
    Vehicles,
    World,
    Weather,
}

/// What a place in the window does when clicked.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Hit {
    Title,
    Close,
    Tab(Tab),
    Do(Action),
    Search,
    /// A vehicle class (`None`: all of them).
    Chip(Option<u32>),
    /// The vehicle classes shown to choose from (or hidden again).
    Categories,
    Row(usize),
    /// The amount of cash to add, set to this.
    CashAmount(i64),
    ScrollUp,
    ScrollDown,
    Reload,
    /// The first-person view, switched as F7 does it.
    FirstPerson,
    /// A weather of `companion::WEATHERS` (`None`: the game's own).
    Weather(Option<usize>),
    /// Only the vehicles the player has been in (`garage`).
    Mapped,
}

/// What is drawn at a place.
#[derive(Clone, Debug, PartialEq)]
enum Look {
    Tab(&'static str, bool),
    Button(String, bool),
    Toggle(&'static str, bool),
    Star(u8),
    Search(String),
    Amount(String),
    Chip(String, bool),
    Row(String, String, bool),
    Arrow(bool),
    Label(String),
}

#[derive(Clone, Debug, PartialEq)]
struct Elem {
    rect: (f32, f32, f32, f32),
    hit: Option<Hit>,
    look: Look,
}

/// The window's state.
struct Ui {
    tab: Tab,
    search: String,
    filter: Option<u32>,
    /// Only the vehicles the player has been in.
    mapped: bool,
    /// The vehicle classes shown in place of the list, to choose one.
    picking: bool,
    scroll: usize,
    hover: Option<Hit>,
    /// The cursor's offset in the window while it is dragged by its title (output pixels).
    drag: Option<(i32, i32)>,
    models: Vec<Model>,
    loading: bool,
    /// The last wanted level asked for (shown lit).
    wanted: u8,
    /// The cash to add (typed on the player tab, or a preset).
    cash: i64,
    /// Keys held at the last poll, and the left button.
    held: Vec<u8>,
    button: bool,
    /// What was painted last.
    shown: Option<(Vec<Elem>, String, bool, Option<Hit>, u8)>,
}

static OPEN: AtomicBool = AtomicBool::new(false);
static F11_HELD: AtomicBool = AtomicBool::new(false);
static UI: Mutex<Option<Ui>> = Mutex::new(None);
/// Wheel notches not yet taken by [`poll`].
static WHEEL: AtomicI32 = AtomicI32::new(0);
static MODELS: Mutex<Option<Vec<Model>>> = Mutex::new(None);

/// Whether the trainer's window is open (the title then gets no input, and the mouse is let go).
pub fn is_open() -> bool {
    OPEN.load(Relaxed)
}

/// The wheel turned while the window is open (`delta` as WM_MOUSEWHEEL gives it).
pub fn wheel(delta: i16) {
    // +120 a notch away from the user: up the list.
    let notches = -(i32::from(delta) / 120).clamp(-10, 10);
    WHEEL.fetch_add(
        if notches == 0 {
            -i32::from(delta.signum())
        } else {
            notches
        },
        Relaxed,
    );
}

/// One input poll with the keys held now: F11 opens or closes the window; while it is open it
/// takes the input (true: the title gets none).
pub fn poll(keys: &[u8]) -> bool {
    let f11 = keys.contains(&F11);
    if F11_HELD.swap(f11, Relaxed) != f11 && f11 {
        let open = !OPEN.load(Relaxed);
        OPEN.store(open, Relaxed);
        if open {
            let mut ui = UI.lock().unwrap_or_else(|e| e.into_inner());
            let ui = ui.get_or_insert_with(new_ui);
            ui.held = keys.to_vec();
            ui.shown = None;
            ui.drag = None;
            show(ui);
        } else {
            larp_gpu::overlay::hide_window();
        }
        return true;
    }
    if !OPEN.load(Relaxed) {
        return false;
    }
    let mut guard = UI.lock().unwrap_or_else(|e| e.into_inner());
    let ui = guard.get_or_insert_with(new_ui);
    take_models(ui);
    // Keys: the ones pressed since the last poll.
    let pressed: Vec<u8> = keys
        .iter()
        .copied()
        .filter(|k| !ui.held.contains(k))
        .collect();
    ui.held = keys.to_vec();
    let shift = keys.contains(&0x10) || keys.contains(&0xA0) || keys.contains(&0xA1);
    for vk in pressed {
        match vk {
            0x1B => {
                drop(guard);
                OPEN.store(false, Relaxed);
                larp_gpu::overlay::hide_window();
                return true;
            }
            0x09 => {
                const ORDER: [Tab; 4] = [Tab::Player, Tab::Vehicles, Tab::World, Tab::Weather];
                let i = ORDER.iter().position(|t| *t == ui.tab).unwrap_or(0);
                ui.tab = ORDER[if shift { (i + 3) % 4 } else { (i + 1) % 4 }];
                ui.scroll = 0;
            }
            0x26 => ui.scroll = ui.scroll.saturating_sub(1),
            0x28 => ui.scroll += 1,
            0x21 => ui.scroll = ui.scroll.saturating_sub(LIST_ROWS),
            0x22 => ui.scroll += LIST_ROWS,
            0x08 if ui.tab == Tab::Player => ui.cash /= 10,
            0x30..=0x39 | 0x60..=0x69 if ui.tab == Tab::Player => {
                let digit = i64::from(if vk >= 0x60 { vk - 0x60 } else { vk - 0x30 });
                ui.cash = (ui.cash * 10 + digit).min(MAX_CASH);
            }
            0x08 if ui.tab == Tab::Vehicles => {
                ui.search.pop();
                ui.scroll = 0;
            }
            _ if ui.tab == Tab::Vehicles => {
                if let Some(c) = typed(vk) {
                    if ui.search.chars().count() < 24 {
                        ui.search.push(c);
                        ui.scroll = 0;
                    }
                }
            }
            _ => {}
        }
    }
    let notches = WHEEL.swap(0, Relaxed);
    if notches != 0 {
        ui.scroll = (ui.scroll as i64 + i64::from(notches) * 3).max(0) as usize;
    }
    mouse(ui);
    let rows = filtered(ui).len();
    ui.scroll = ui.scroll.min(rows.saturating_sub(LIST_ROWS));
    show(ui);
    true
}

fn new_ui() -> Ui {
    Ui {
        tab: Tab::Player,
        search: String::new(),
        filter: None,
        mapped: false,
        picking: false,
        scroll: 0,
        hover: None,
        drag: None,
        models: Vec::new(),
        loading: false,
        wanted: 0,
        cash: 100_000,
        held: Vec::new(),
        button: false,
        shown: None,
    }
}

/// The letter a key types into the search, if any.
fn typed(vk: u8) -> Option<char> {
    match vk {
        0x30..=0x39 | 0x41..=0x5A => Some(char::from(vk).to_ascii_lowercase()),
        0x60..=0x69 => Some(char::from(b'0' + vk - 0x60)),
        0x20 => Some(' '),
        _ => None,
    }
}

/// The vehicle models read by the reading thread, when they are there; the reading started when
/// none are and none is under way.
fn take_models(ui: &mut Ui) {
    if let Some(models) = MODELS.lock().unwrap_or_else(|e| e.into_inner()).take() {
        ui.models = models;
        ui.loading = false;
    }
    if ui.models.is_empty() && !ui.loading && ui.tab == Tab::Vehicles {
        load_models(ui);
    }
}

fn load_models(ui: &mut Ui) {
    ui.loading = true;
    let _ = std::thread::Builder::new()
        .name("bravice-trainer-models".into())
        .spawn(|| {
            let models = game::vehicle_models();
            *MODELS.lock().unwrap_or_else(|e| e.into_inner()) = Some(models);
        });
}

// ---------------------------------------------------------------- the mouse

/// The cursor in the window's units, if it is over the game's window and the window was drawn.
fn cursor_in_window() -> Option<((f32, f32), (i32, i32))> {
    use windows_sys::Win32::Foundation::{POINT, RECT};
    use windows_sys::Win32::Graphics::Gdi::ScreenToClient;
    use windows_sys::Win32::System::Threading::GetCurrentProcessId;
    use windows_sys::Win32::UI::WindowsAndMessaging::{
        GetClientRect, GetCursorPos, GetForegroundWindow, GetWindowThreadProcessId,
    };
    let ((x0, y0), (ww, _), (ow, oh)) = larp_gpu::overlay::window_place()?;
    // SAFETY: plain Win32 queries into locals of ours.
    unsafe {
        let hwnd = GetForegroundWindow();
        let mut pid = 0u32;
        GetWindowThreadProcessId(hwnd, &mut pid);
        if hwnd.is_null() || pid != GetCurrentProcessId() {
            return None;
        }
        let mut p = POINT { x: 0, y: 0 };
        let mut r = RECT {
            left: 0,
            top: 0,
            right: 0,
            bottom: 0,
        };
        if GetCursorPos(&mut p) == 0
            || ScreenToClient(hwnd, &mut p) == 0
            || GetClientRect(hwnd, &mut r) == 0
        {
            return None;
        }
        let (cw, ch) = ((r.right - r.left).max(1), (r.bottom - r.top).max(1));
        let ox = (i64::from(p.x) * i64::from(ow) / i64::from(cw)) as i32;
        let oy = (i64::from(p.y) * i64::from(oh) / i64::from(ch)) as i32;
        let k = ww as f32 / W;
        Some((
            ((ox - x0 as i32) as f32 / k, (oy - y0 as i32) as f32 / k),
            (ox, oy),
        ))
    }
}

fn mouse(ui: &mut Ui) {
    use windows_sys::Win32::UI::Input::KeyboardAndMouse::{GetAsyncKeyState, VK_LBUTTON};
    // SAFETY: a plain query.
    let down = unsafe { GetAsyncKeyState(i32::from(VK_LBUTTON)) } as u16 & 0x8000 != 0;
    let pressed = down && !ui.button;
    ui.button = down;
    let Some(((ux, uy), (ox, oy))) = cursor_in_window() else {
        ui.hover = None;
        return;
    };
    if let Some((dx, dy)) = ui.drag {
        if down {
            larp_gpu::overlay::move_window(ox - dx, oy - dy);
            return;
        }
        ui.drag = None;
    }
    let hit = elements(ui)
        .into_iter()
        .rev()
        .find(|e| inside(e.rect, ux, uy))
        .and_then(|e| e.hit);
    ui.hover = hit.filter(|h| *h != Hit::Title);
    if !pressed {
        return;
    }
    match hit {
        Some(Hit::Title) => {
            if let Some(((x0, y0), _, _)) = larp_gpu::overlay::window_place() {
                ui.drag = Some((ox - x0 as i32, oy - y0 as i32));
            }
        }
        Some(Hit::Close) => {
            OPEN.store(false, Relaxed);
            larp_gpu::overlay::hide_window();
        }
        Some(Hit::Tab(t)) => {
            ui.tab = t;
            ui.scroll = 0;
            ui.picking = false;
            take_models(ui);
        }
        Some(Hit::Do(action)) => {
            let action = match action {
                Action::Wanted(n) => {
                    ui.wanted = n;
                    // While a level is kept, the stars change the level kept.
                    if game::held_wanted().is_some() {
                        Action::HoldWanted(Some(n))
                    } else {
                        action
                    }
                }
                other => other,
            };
            game::ask(action);
        }
        Some(Hit::CashAmount(amount)) => ui.cash = amount,
        Some(Hit::Chip(class)) => {
            if class.is_none() {
                ui.mapped = false;
            }
            ui.filter = class;
            ui.picking = false;
            ui.scroll = 0;
        }
        Some(Hit::Categories) => ui.picking = !ui.picking,
        Some(Hit::Mapped) => {
            ui.mapped = !ui.mapped;
            ui.picking = false;
            ui.scroll = 0;
        }
        Some(Hit::Weather(w)) => super::companion::set_weather(w),
        Some(Hit::Row(i)) => {
            if let Some(m) = filtered(ui).get(i) {
                game::ask(Action::Spawn(m.hash));
            }
        }
        Some(Hit::ScrollUp) => ui.scroll = ui.scroll.saturating_sub(LIST_ROWS),
        Some(Hit::ScrollDown) => ui.scroll += LIST_ROWS,
        Some(Hit::Reload) if !ui.loading => {
            ui.models.clear();
            load_models(ui);
        }
        Some(Hit::FirstPerson) => crate::settings::set_first_person(!crate::firstperson::on()),
        Some(Hit::Search) | Some(Hit::Reload) | None => {}
    }
}

fn inside((x0, y0, x1, y1): (f32, f32, f32, f32), x: f32, y: f32) -> bool {
    x >= x0 && x < x1 && y >= y0 && y < y1
}

// ---------------------------------------------------------------- what is shown

/// A vehicle type's name (`[info+0x1dc]`: 1 a plane, 5 a helicopter, 6 a blimp, as larp's
/// `vehicle` reads it; the others are not known yet and are shown by their number).
fn kind_name(kind: u32) -> String {
    match kind {
        1 => "Avião".to_owned(),
        5 => "Helicóptero".to_owned(),
        6 => "Dirigível".to_owned(),
        k => format!("Tipo {k}"),
    }
}

/// A model's category: its class's name, else (class not read) its type's.
fn category(m: &Model) -> String {
    if m.class == game::NO_CLASS {
        kind_name(m.kind)
    } else {
        super::garage::class_name(m.class)
    }
}

/// A model's name in the list: the game's cheat vehicles by their cheat number; the others by
/// their category and the start of their code (the game keeps no names).
fn model_name(m: &Model) -> String {
    if let Some(name) = super::garage::display(m.hash) {
        return name;
    }
    match game::cheat_number(m.hash) {
        Some(n) => format!("Veículo especial {n}"),
        None => format!("{} {:08X}", category(m), m.hash >> 32),
    }
}

/// The vehicles the player has been in, as models (the type the game's list gives, if it has
/// them; the class seen when they got in), the last first.
fn mapped_models(ui: &Ui) -> Vec<Model> {
    super::garage::mapped()
        .iter()
        .rev()
        .map(|v| {
            let known = ui.models.iter().find(|m| m.hash == v.key);
            Model {
                hash: v.key,
                kind: known.map_or(0, |m| m.kind),
                class: if v.class < 32 {
                    v.class
                } else {
                    known.map_or(game::NO_CLASS, |m| m.class)
                },
            }
        })
        .collect()
}

/// The models of the list chosen (all, or the mapped ones).
fn pool(ui: &Ui) -> Vec<Model> {
    if ui.mapped {
        mapped_models(ui)
    } else {
        ui.models.clone()
    }
}

/// The classes the list chosen has, each with how many models, in the game's order.
fn categories(ui: &Ui) -> Vec<(u32, usize)> {
    let mut out: Vec<(u32, usize)> = Vec::new();
    for m in pool(ui) {
        if m.class == game::NO_CLASS {
            continue;
        }
        match out.iter_mut().find(|c| c.0 == m.class) {
            Some(c) => c.1 += 1,
            None => out.push((m.class, 1)),
        }
    }
    out.sort_unstable();
    out
}

/// The models the search and the category let through.
fn filtered(ui: &Ui) -> Vec<Model> {
    let words: Vec<String> = ui
        .search
        .split_whitespace()
        .map(str::to_lowercase)
        .collect();
    pool(ui)
        .iter()
        .filter(|m| ui.filter.is_none_or(|k| m.class == k))
        .filter(|m| {
            let text =
                format!("{} {} {:016x}", model_name(m), category(m), m.hash).to_lowercase();
            words.iter().all(|w| text.contains(w.as_str()))
        })
        .copied()
        .collect()
}

/// Everything in the window, in its units, drawn in this order (the last on top).
fn elements(ui: &Ui) -> Vec<Elem> {
    let mut out = Vec::new();
    let mut put = |rect, hit, look| out.push(Elem { rect, hit, look });
    put(
        (0.0, 0.0, W, 56.0),
        Some(Hit::Title),
        Look::Label(String::new()),
    );
    put(
        (W - 52.0, 12.0, W - 16.0, 44.0),
        Some(Hit::Close),
        Look::Button("×".to_owned(), false),
    );
    let tabs = [
        (Tab::Player, "JOGADOR"),
        (Tab::Vehicles, "VEÍCULOS"),
        (Tab::World, "MUNDO"),
        (Tab::Weather, "CLIMA"),
    ];
    let tw = (W - 2.0 * PAD) / 4.0;
    for (i, (tab, name)) in tabs.into_iter().enumerate() {
        let x = PAD + i as f32 * tw;
        put(
            (x, 68.0, x + tw - 8.0, 108.0),
            Some(Hit::Tab(tab)),
            Look::Tab(name, ui.tab == tab),
        );
    }
    let half = (W - 2.0 * PAD - 12.0) / 2.0;
    match ui.tab {
        Tab::Player => {
            put(
                (PAD, 128.0, W - PAD, 176.0),
                Some(Hit::Do(Action::God(!game::god()))),
                Look::Toggle("Imortal", game::god()),
            );
            put(
                (PAD, 184.0, W - PAD, 232.0),
                Some(Hit::Do(Action::NeverWanted(!game::never_wanted()))),
                Look::Toggle("Nunca procurado", game::never_wanted()),
            );
            let held = game::held_wanted();
            put(
                (PAD, 240.0, W - PAD, 288.0),
                Some(Hit::Do(Action::HoldWanted(if held.is_some() {
                    None
                } else {
                    Some(ui.wanted)
                }))),
                Look::Toggle("Travar no nível escolhido", held.is_some()),
            );
            put(
                (PAD, 298.0, W - PAD, 326.0),
                None,
                Look::Label("NÍVEL DE PROCURADO".to_owned()),
            );
            let sw = (W - 2.0 * PAD - 5.0 * 10.0) / 6.0;
            for n in 0..=5u8 {
                let x = PAD + f32::from(n) * (sw + 10.0);
                put(
                    (x, 332.0, x + sw, 384.0),
                    Some(Hit::Do(Action::Wanted(n))),
                    Look::Star(n),
                );
            }
            put(
                (PAD, 398.0, W - PAD, 426.0),
                None,
                Look::Label("DINHEIRO (DIGITE O VALOR)".to_owned()),
            );
            put(
                (PAD, 432.0, W - PAD, 480.0),
                None,
                Look::Amount(dollars(ui.cash)),
            );
            let presets = [
                (10_000, "10 mil"),
                (100_000, "100 mil"),
                (1_000_000, "1 mi"),
                (10_000_000, "10 mi"),
                (0, "Limpar"),
            ];
            let pw = (W - 2.0 * PAD - 4.0 * 8.0) / 5.0;
            for (i, (amount, name)) in presets.into_iter().enumerate() {
                let x = PAD + i as f32 * (pw + 8.0);
                put(
                    (x, 488.0, x + pw, 528.0),
                    Some(Hit::CashAmount(amount)),
                    Look::Button(name.to_owned(), false),
                );
            }
            put(
                (PAD, 538.0, W - PAD, 586.0),
                Some(Hit::Do(Action::Cash(ui.cash.max(1)))),
                Look::Button(format!("Adicionar {}", dollars(ui.cash.max(1))), false),
            );
            put(
                (PAD, 606.0, W - PAD, 654.0),
                Some(Hit::Do(Action::Heal)),
                Look::Button("Curar agora".to_owned(), false),
            );
        }
        Tab::Vehicles => {
            put(
                (PAD, 124.0, W - PAD, 168.0),
                Some(Hit::Search),
                Look::Search(ui.search.clone()),
            );
            put(
                (PAD, 176.0, PAD + half, 216.0),
                Some(Hit::Do(Action::Repair)),
                Look::Button("Consertar veículo".to_owned(), false),
            );
            put(
                (W - PAD - half, 176.0, W - PAD, 216.0),
                Some(Hit::Do(Action::AutoRepair(!game::auto_repair()))),
                Look::Toggle("Auto-reparo", game::auto_repair()),
            );
            // The chips: all, the vehicles the player has been in, the category (its picker).
            let mapped = format!("Mapeados ({})", super::garage::mapped().len());
            let chosen = ui.filter.map_or("Categorias…".to_owned(), |c| {
                format!("Categoria: {}", super::garage::class_name(c))
            });
            let mut x = PAD;
            for (name, hit, on) in [
                (
                    "Todos".to_owned(),
                    Hit::Chip(None),
                    !ui.mapped && ui.filter.is_none() && !ui.picking,
                ),
                (mapped, Hit::Mapped, ui.mapped),
                (chosen, Hit::Categories, ui.picking || ui.filter.is_some()),
            ] {
                let w = (22.0 + 9.5 * name.chars().count() as f32).min(W - PAD - x);
                put((x, 224.0, x + w, 256.0), Some(hit), Look::Chip(name, on));
                x += w + 8.0;
            }
            let list = filtered(ui);
            let bottom = LIST_TOP + LIST_ROWS as f32 * ROW_H;
            if ui.picking {
                // The classes there are, three to a row, each with how many models.
                let classes = categories(ui);
                if classes.is_empty() {
                    put(
                        (PAD, LIST_TOP, W - PAD, LIST_TOP + ROW_H),
                        None,
                        Look::Label("Nenhuma categoria lida ainda (clique em Atualizar).".to_owned()),
                    );
                }
                let cw = (W - 2.0 * PAD - 16.0) / 3.0;
                for (n, (class, count)) in classes.into_iter().take(30).enumerate() {
                    let x0 = PAD + (n % 3) as f32 * (cw + 8.0);
                    let y0 = LIST_TOP + (n / 3) as f32 * 36.0;
                    let name = super::garage::class_name(class);
                    let label = format!("{name} · {count}");
                    put(
                        (x0, y0, x0 + cw, y0 + 30.0),
                        Some(Hit::Chip(Some(class))),
                        Look::Chip(label, ui.filter == Some(class)),
                    );
                }
            } else {
                if list.is_empty() {
                    let text = if ui.mapped && super::garage::mapped().is_empty() {
                        "Nenhum ainda: entre em um veículo no jogo e ele aparece aqui.".to_owned()
                    } else if ui.loading {
                        "Lendo os veículos do jogo…".to_owned()
                    } else if ui.models.is_empty() {
                        "Nenhum veículo lido ainda (entre no mundo do jogo e clique em Atualizar)."
                            .to_owned()
                    } else {
                        "Nada encontrado.".to_owned()
                    };
                    put(
                        (PAD, LIST_TOP, W - PAD, LIST_TOP + ROW_H),
                        None,
                        Look::Label(text),
                    );
                }
                for (slot, i) in (ui.scroll..list.len()).take(LIST_ROWS).enumerate() {
                    let m = &list[i];
                    let y = LIST_TOP + slot as f32 * ROW_H;
                    let tag = if game::cheat_number(m.hash).is_some() {
                        format!("{} ★", category(m))
                    } else {
                        category(m)
                    };
                    put(
                        (PAD, y, W - PAD - 40.0, y + ROW_H - 4.0),
                        Some(Hit::Row(i)),
                        Look::Row(model_name(m), tag, false),
                    );
                }
                put(
                    (W - PAD - 32.0, LIST_TOP, W - PAD, LIST_TOP + 40.0),
                    Some(Hit::ScrollUp),
                    Look::Arrow(true),
                );
                put(
                    (W - PAD - 32.0, bottom - 44.0, W - PAD, bottom - 4.0),
                    Some(Hit::ScrollDown),
                    Look::Arrow(false),
                );
            }
            let shown = format!(
                "{} de {} veículos  ·  clique para criar à sua frente",
                list.len(),
                ui.models.len()
            );
            put(
                (PAD, bottom + 4.0, W - PAD - 130.0, bottom + 36.0),
                None,
                Look::Label(shown),
            );
            put(
                (W - PAD - 120.0, bottom + 2.0, W - PAD, bottom + 38.0),
                Some(Hit::Reload),
                Look::Button("Atualizar".to_owned(), false),
            );
        }
        Tab::World => {
            put(
                (PAD, 124.0, W - PAD, 156.0),
                None,
                Look::Label("CLIMA".to_owned()),
            );
            put(
                (PAD, 160.0, W - PAD, 208.0),
                Some(Hit::Tab(Tab::Weather)),
                Look::Button("Escolher o clima…".to_owned(), false),
            );
            put(
                (PAD, 228.0, W - PAD, 260.0),
                None,
                Look::Label("HORÁRIO".to_owned()),
            );
            let (cols, gap) = (6usize, 8.0);
            let cw = (W - 2.0 * PAD - gap * (cols as f32 - 1.0)) / cols as f32;
            for h in 0..24u8 {
                let (c, r) = (usize::from(h) % cols, usize::from(h) / cols);
                let x = PAD + c as f32 * (cw + gap);
                let y = 266.0 + r as f32 * 52.0;
                put(
                    (x, y, x + cw, y + 44.0),
                    Some(Hit::Do(Action::Hour(h))),
                    Look::Button(format!("{h:02}:00"), false),
                );
            }
            put(
                (PAD, 486.0, W - PAD, 518.0),
                None,
                Look::Label("CÂMERA".to_owned()),
            );
            put(
                (PAD, 524.0, W - PAD, 572.0),
                Some(Hit::FirstPerson),
                Look::Toggle("Primeira pessoa", crate::firstperson::on()),
            );
        }
        Tab::Weather => {
            put(
                (PAD, 120.0, W - PAD, 150.0),
                None,
                Look::Label("Escolha o clima (fica fixo até voltar ao normal):".to_owned()),
            );
            let chosen = super::companion::weather_chosen();
            let (cols, gap) = (3usize, 8.0);
            let cw = (W - 2.0 * PAD - gap * (cols as f32 - 1.0)) / cols as f32;
            let names = std::iter::once((None, "Normal do jogo")).chain(
                super::companion::WEATHERS
                    .iter()
                    .enumerate()
                    .map(|(i, (_, label))| (Some(i), *label)),
            );
            for (n, (index, label)) in names.enumerate() {
                let (c, r) = (n % cols, n / cols);
                let x = PAD + c as f32 * (cw + gap);
                let y = 156.0 + r as f32 * 44.0;
                put(
                    (x, y, x + cw, y + 38.0),
                    Some(Hit::Weather(index)),
                    Look::Chip(label.to_owned(), chosen == index),
                );
            }
        }
    }
    out
}

/// `n` dollars, with thousands separators.
fn dollars(n: i64) -> String {
    let digits = n.unsigned_abs().to_string();
    let mut out = String::from("$");
    for (i, c) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i).is_multiple_of(3) {
            out.push('.');
        }
        out.push(c);
    }
    out
}

/// Paints the window again if what it shows changed.
fn show(ui: &mut Ui) {
    let mut elems = elements(ui);
    for e in &mut elems {
        let hovered = e.hit.is_some() && e.hit == ui.hover;
        match &mut e.look {
            Look::Button(_, h) | Look::Row(_, _, h) => *h = hovered,
            _ => {}
        }
    }
    // The lit star: the level last asked for.
    let wanted = ui.wanted;
    let (status, ok, _) = game::status();
    let hover = ui.hover;
    let now = (elems, status, ok, hover, wanted);
    if ui.shown.as_ref() == Some(&now) {
        return;
    }
    ui.shown = Some(now.clone());
    larp_gpu::overlay::show_window(Arc::new(move |w, h| {
        paint(&now.0, &now.1, now.2, wanted, hover, w, h)
    }));
}

// ---------------------------------------------------------------- painting

/// The window's scale on an output `h` lines high.
fn scale(w: u32, h: u32) -> f32 {
    (h as f32 / 1080.0)
        .min(w as f32 / 1920.0 * 1.4)
        .clamp(0.5, 3.0)
}

fn font(face: &'static str, size: f32, k: f32, weight: i32) -> Font {
    (face, (size * k).round().max(8.0) as u32, weight)
}

#[allow(clippy::too_many_arguments)]
fn paint(
    elems: &[Elem],
    status: &str,
    ok: bool,
    wanted: u8,
    hover: Option<Hit>,
    w: u32,
    h: u32,
) -> Option<(u32, u32, Vec<[u8; 4]>)> {
    let k = scale(w, h);
    let (pw, ph) = ((W * k).round() as u32, (H * k).round() as u32);
    if pw > w || ph > h || pw < 64 {
        return None;
    }
    let mut c = Canvas::new(pw, ph, false)?;
    let s = |v: f32| v * k;
    // The ground: the F1 menu's night-blue to violet, nearly solid.
    {
        let (fw, fh) = ((pw.max(2) - 1) as f32, (ph.max(2) - 1) as f32);
        let px = c.px();
        for y in 0..ph as usize {
            let t = y as f32 / fh;
            let (l, r) = (mix_rgb(PLUM_TL, PLUM_BL, t), mix_rgb(PLUM_TR, PLUM_BR, t));
            for x in 0..pw as usize {
                let col = mix_rgb(l, r, x as f32 / fw);
                let i = (y * pw as usize + x) * 4;
                px[i..i + 4].copy_from_slice(&[col.2, col.1, col.0, 242]);
            }
        }
    }
    // The neon frame: magenta to cyan along the top and down the left, a thin line around.
    c.gradient(0.0, 0.0, pw as f32, s(4.0).max(2.0), PINK, CYAN);
    c.outline(
        0.0,
        0.0,
        pw as f32,
        ph as f32,
        s(1.5).max(1.0),
        (0x3A, 0x2A, 0x66),
        1.0,
    );
    let title = font(TITLE_FACE, 30.0, k, 400);
    let head = font(TITLE_FACE, 22.0, k, 400);
    let body = font(BODY_FACE, 16.0, k, 400);
    let small = font(BODY_FACE, 13.0, k, 400);
    c.text(s(PAD), s(32.0), "BRAVIce", title, PINK);
    let bw = c.width("BRAVIce ", title);
    c.text(s(PAD) + bw, s(32.0), "TRAINER", title, WHITE);
    let tw = c.width("TRAINER  ", title);
    c.text(
        s(PAD) + bw + tw,
        s(33.0),
        "F11 · arraste pelo título",
        small,
        DIM,
    );
    c.gradient(s(PAD), s(56.0), s(W - PAD), s(58.0), PINK, CYAN);

    for e in elems {
        let (x0, y0, x1, y1) = (s(e.rect.0), s(e.rect.1), s(e.rect.2), s(e.rect.3));
        let mid = (y0 + y1) / 2.0;
        let hovered = e.hit.is_some() && e.hit == hover;
        match &e.look {
            Look::Tab(name, on) => {
                if *on {
                    c.gradient(x0, y0, x1, y1, PINK, (0xB0, 0x3C, 0xE0));
                } else {
                    c.rect(
                        x0,
                        y0,
                        x1,
                        y1,
                        (0x1A, 0x1E, 0x3C),
                        if hovered { 1.0 } else { 0.85 },
                        true,
                    );
                }
                let tw = c.width(name, head);
                c.text(
                    (x0 + x1 - tw) / 2.0,
                    mid,
                    name,
                    head,
                    if *on { WHITE } else { LILAC },
                );
            }
            Look::Button(label, hot) => {
                let close = label == "×";
                let ground = if *hot {
                    if close { PINK } else { (0x2A, 0x5C, 0x9A) }
                } else {
                    (0x16, 0x1C, 0x3A)
                };
                c.rect(x0, y0, x1, y1, ground, 1.0, true);
                c.outline(
                    x0,
                    y0,
                    x1,
                    y1,
                    s(1.0).max(1.0),
                    if *hot { CYAN } else { (0x34, 0x3E, 0x6E) },
                    1.0,
                );
                let f = if close {
                    font(BODY_FACE, 22.0, k, 600)
                } else {
                    body
                };
                let tw = c.width(label, f);
                c.text(
                    (x0 + x1 - tw) / 2.0,
                    mid,
                    label,
                    f,
                    if *hot { WHITE } else { IVORY },
                );
            }
            Look::Toggle(label, on) => {
                c.rect(
                    x0,
                    y0,
                    x1,
                    y1,
                    if hovered {
                        (0x1E, 0x26, 0x4C)
                    } else {
                        (0x14, 0x19, 0x34)
                    },
                    1.0,
                    true,
                );
                c.text(x0 + s(16.0), mid, label, body, IVORY);
                let (tw, th) = (s(52.0), s(26.0));
                let tx = x1 - s(16.0) - tw;
                c.capsule(
                    tx,
                    mid - th / 2.0,
                    tw,
                    th,
                    if *on { CYAN } else { (0x3A, 0x40, 0x60) },
                );
                let r = th / 2.0 - s(3.0);
                c.disc(
                    if *on {
                        tx + tw - th / 2.0
                    } else {
                        tx + th / 2.0
                    },
                    mid,
                    r,
                    if *on { INK } else { DIM },
                );
                let word = if *on { "LIGADO" } else { "DESLIGADO" };
                let ww = c.width(word, small);
                c.text(
                    tx - s(12.0) - ww,
                    mid,
                    word,
                    small,
                    if *on { CYAN } else { DIM },
                );
            }
            Look::Star(n) => {
                let lit = *n <= wanted && *n > 0 || (*n == 0 && wanted == 0);
                let ground = if *n == wanted {
                    PINK
                } else if hovered {
                    (0x2A, 0x5C, 0x9A)
                } else {
                    (0x16, 0x1C, 0x3A)
                };
                c.rect(x0, y0, x1, y1, ground, 1.0, true);
                c.outline(
                    x0,
                    y0,
                    x1,
                    y1,
                    s(1.0).max(1.0),
                    if lit { CYAN } else { (0x34, 0x3E, 0x6E) },
                    1.0,
                );
                let text = if *n == 0 {
                    "0".to_owned()
                } else {
                    format!("{n}★")
                };
                let f = font(TITLE_FACE, 24.0, k, 400);
                let tw = c.width(&text, f);
                c.text((x0 + x1 - tw) / 2.0, mid, &text, f, WHITE);
            }
            Look::Search(text) => {
                c.rect(x0, y0, x1, y1, (0x0A, 0x0E, 0x22), 1.0, true);
                c.outline(x0, y0, x1, y1, s(1.5).max(1.0), CYAN, 1.0);
                if text.is_empty() {
                    c.text(
                        x0 + s(14.0),
                        mid,
                        "Pesquisar: digite nome, tipo ou código…",
                        body,
                        DIM,
                    );
                } else {
                    c.text(x0 + s(14.0), mid, &format!("{text}▏"), body, WHITE);
                }
            }
            Look::Amount(text) => {
                c.rect(x0, y0, x1, y1, (0x0A, 0x0E, 0x22), 1.0, true);
                c.outline(x0, y0, x1, y1, s(1.5).max(1.0), PINK, 1.0);
                let f = font(TITLE_FACE, 28.0, k, 400);
                let tw = c.width(text, f);
                c.text((x0 + x1 - tw) / 2.0, mid, text, f, WHITE);
            }
            Look::Chip(name, on) => {
                c.capsule(
                    x0,
                    y0,
                    x1 - x0,
                    y1 - y0,
                    if *on {
                        CYAN
                    } else if hovered {
                        (0x2A, 0x34, 0x60)
                    } else {
                        (0x1A, 0x20, 0x40)
                    },
                );
                let tw = c.width(name, small);
                c.text(
                    (x0 + x1 - tw) / 2.0,
                    mid,
                    name,
                    small,
                    if *on { INK } else { LILAC },
                );
            }
            Look::Row(name, tag, hot) => {
                if *hot {
                    c.gradient(x0, y0, x1, y1, (0x2A, 0x5C, 0x9A), (0x5A, 0x2A, 0x8A));
                } else {
                    c.rect(x0, y0, x1, y1, (0x14, 0x19, 0x34), 1.0, true);
                }
                c.rect(
                    x0,
                    y0,
                    x0 + s(3.0),
                    y1,
                    if tag.ends_with('★') { PINK } else { CYAN },
                    1.0,
                    true,
                );
                let tag_w = c.width(tag, small);
                let room = (x1 - x0) - s(40.0) - tag_w;
                let name = c.fitted(name, body, room);
                c.text(x0 + s(14.0), mid, &name, body, WHITE);
                c.text(
                    x1 - s(12.0) - tag_w,
                    mid,
                    tag,
                    small,
                    if *hot { WHITE } else { LILAC },
                );
            }
            Look::Arrow(up) => {
                c.rect(
                    x0,
                    y0,
                    x1,
                    y1,
                    if hovered {
                        (0x2A, 0x5C, 0x9A)
                    } else {
                        (0x16, 0x1C, 0x3A)
                    },
                    1.0,
                    true,
                );
                let (cx, cy, r) = ((x0 + x1) / 2.0, mid, s(7.0));
                let t = s(2.5).max(1.0);
                if *up {
                    c.line((cx - r, cy + r / 2.0), (cx, cy - r / 2.0), t, CYAN);
                    c.line((cx, cy - r / 2.0), (cx + r, cy + r / 2.0), t, CYAN);
                } else {
                    c.line((cx - r, cy - r / 2.0), (cx, cy + r / 2.0), t, CYAN);
                    c.line((cx, cy + r / 2.0), (cx + r, cy - r / 2.0), t, CYAN);
                }
            }
            Look::Label(text) if !text.is_empty() => {
                let f = if text.chars().all(|ch| !ch.is_lowercase()) {
                    head
                } else {
                    small
                };
                let colour = if f == head { CYAN } else { DIM };
                let text = c.fitted(text, f, x1 - x0);
                c.text(x0, mid, &text, f, colour);
            }
            Look::Label(_) => {}
        }
    }
    // The game's last answer, at the foot.
    let foot = s(H - 34.0);
    c.rect(
        0.0,
        s(H - 64.0),
        pw as f32,
        ph as f32,
        (0x08, 0x0B, 0x1C),
        0.9,
        true,
    );
    c.gradient(0.0, s(H - 64.0), pw as f32, s(H - 63.0), PINK, CYAN);
    let (mark, colour): (&str, Rgb) = if status.is_empty() {
        ("", DIM)
    } else if ok {
        ("● ", CYAN)
    } else {
        ("● ", PINK)
    };
    let text = if status.is_empty() {
        "Pronto. Esc ou F11 fecha.".to_owned()
    } else {
        format!("{mark}{status}")
    };
    let text = c.fitted(&text, body, s(W - 2.0 * PAD));
    c.text(s(PAD), foot, &text, body, colour);
    Some((pw, ph, c.finish()))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ui(tab: Tab) -> Ui {
        let mut ui = new_ui();
        ui.tab = tab;
        ui.models = vec![
            Model {
                hash: 0x1d27_91ce_e56c_976b,
                kind: 5,
                class: 15,
            },
            Model {
                hash: 0x0123_4567_89ab_cdef,
                kind: 0,
                class: 2,
            },
        ];
        ui
    }

    #[test]
    fn the_search_finds_by_category_and_code() {
        let mut u = ui(Tab::Vehicles);
        u.search = "helic".to_owned();
        assert_eq!(filtered(&u).len(), 1);
        u.search = "01234567".to_owned();
        assert_eq!(filtered(&u).len(), 1);
        u.search = "especial 7".to_owned();
        assert_eq!(filtered(&u).len(), 1);
        u.search = "suv".to_owned();
        assert_eq!(filtered(&u).len(), 1);
        u.search.clear();
        u.filter = Some(2);
        assert_eq!(filtered(&u).len(), 1);
        assert_eq!(categories(&u), vec![(2, 1), (15, 1)]);
        u.picking = true;
        assert!(
            elements(&u)
                .iter()
                .any(|e| e.hit == Some(Hit::Chip(Some(15))))
        );
    }

    #[test]
    fn every_tab_fits_and_paints() {
        for tab in [Tab::Player, Tab::Vehicles, Tab::World, Tab::Weather] {
            let u = ui(tab);
            for e in elements(&u) {
                assert!(
                    e.rect.0 >= 0.0 && e.rect.2 <= W && e.rect.1 >= 0.0 && e.rect.3 <= H - 64.0,
                    "{tab:?} {e:?}"
                );
            }
            let painted = paint(
                &elements(&u),
                "Veículo criado à sua frente.",
                true,
                2,
                None,
                1920,
                1080,
            );
            let (w, h, px) = painted.expect("painted");
            assert_eq!((w, h), (640, 760));
            assert_eq!(px.len(), 640 * 760);
        }
    }

    #[test]
    fn keys_type_letters_and_digits() {
        assert_eq!(typed(0x41), Some('a'));
        assert_eq!(typed(0x37), Some('7'));
        assert_eq!(typed(0x62), Some('2'));
        assert_eq!(typed(0x70), None);
    }
}

#[cfg(test)]
mod preview {
    use super::*;

    /// Writes the three tabs side by side to `BRAVICE_TRAINER_PREVIEW` (a .bmp), to look at.
    #[test]
    #[ignore = "writes a picture to look at"]
    fn picture() {
        let Some(path) = std::env::var_os("BRAVICE_TRAINER_PREVIEW") else {
            return;
        };
        let mut u = new_ui();
        u.models = (0..40u64)
            .map(|i| Model {
                hash: 0x1d27_91ce_e56c_976b ^ (i << 40),
                kind: [0, 1, 5, 3, 0, 6][i as usize % 6],
                class: i as u32 % 30,
            })
            .collect();
        u.models[0].hash = 0x1d27_91ce_e56c_976b;
        u.search = "ti".to_owned();
        let pics: Vec<_> = [
            (Tab::Player, false),
            (Tab::Vehicles, false),
            (Tab::Vehicles, true),
            (Tab::World, false),
            (Tab::Weather, false),
        ]
        .into_iter()
        .map(|(t, picking)| {
                u.tab = t;
                u.picking = picking;
                if t == Tab::Vehicles {
                    u.search.clear();
                }
                let hover = if t == Tab::Vehicles {
                    Some(Hit::Row(2))
                } else {
                    Some(Hit::Do(Action::Heal))
                };
                let mut e = elements(&u);
                for x in &mut e {
                    if let Look::Button(_, h) | Look::Row(_, _, h) = &mut x.look {
                        *h = x.hit == hover;
                    }
                }
                paint(
                    &e,
                    "Veículo criado à sua frente.",
                    true,
                    2,
                    hover,
                    1920,
                    1080,
                )
                .unwrap()
            })
            .collect();
        let (w, h) = (pics.iter().map(|p| p.0).sum::<u32>() + 40, pics[0].1 + 20);
        let mut out = vec![[20u8, 20, 20, 255]; (w * h) as usize];
        let mut x0 = 10;
        for (pw, ph, px) in &pics {
            for y in 0..*ph {
                for x in 0..*pw {
                    out[((y + 10) * w + x0 + x) as usize] = px[(y * pw + x) as usize];
                }
            }
            x0 += pw + 10;
        }
        let mut bmp = Vec::new();
        let size = 54 + w * h * 4;
        bmp.extend(b"BM");
        bmp.extend(size.to_le_bytes());
        bmp.extend([0u8; 4]);
        bmp.extend(54u32.to_le_bytes());
        bmp.extend(40u32.to_le_bytes());
        bmp.extend((w as i32).to_le_bytes());
        bmp.extend((-(h as i32)).to_le_bytes());
        bmp.extend(1u16.to_le_bytes());
        bmp.extend(32u16.to_le_bytes());
        bmp.extend([0u8; 24]);
        for [r, g, b, _] in out {
            bmp.extend([b, g, r, 255]);
        }
        std::fs::write(path, bmp).unwrap();
    }
}
