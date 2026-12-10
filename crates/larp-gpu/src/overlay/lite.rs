//! BRAVIce: the F3 reader, a single line in the top left corner (frames per second, with frame
//! generation the frames shown too, frame time, the processor share and memory of the process,
//! how busy the card was, and its memory), for playing with the numbers in sight at almost no
//! cost.
//!
//! Nothing runs on the recording threads and nothing per frame: the host's meter hands its
//! figures over once a second ([`second`]), the line is put together then, and only when its
//! text changed is it laid out again (one row of text, drawn on the processor once). Each present
//! while it shows copies the finished picture, as every corner panel does. F9's panel (larp's)
//! and this one share the corner: turning one on turns the other off.

use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering};

use super::{Band, Panel, Row, Span, Tone};

/// Whether the reader shows.
static ON: AtomicBool = AtomicBool::new(false);
/// Whether F3 was held at the last look.
static HELD: AtomicBool = AtomicBool::new(false);
/// The text last shown (laid out again only when it changes).
static LAST: Mutex<String> = Mutex::new(String::new());

/// Whether the reader shows now.
pub fn on() -> bool {
    ON.load(Ordering::Relaxed)
}

/// F3 seen held or not (by the title's input): a press shows or hides the reader.
pub fn key(held: bool) {
    if HELD.swap(held, Ordering::AcqRel) != held && held {
        toggle();
    }
}

/// Shows the reader if hidden, hides it if shown.
pub fn toggle() {
    let now = !ON.fetch_xor(true, Ordering::AcqRel);
    if now {
        // The corner is the reader's: larp's F9 panel goes.
        super::perf::set_size(super::perf::Size::Off);
        // Shown at once, with what is known; the next second fills it in.
        LAST.lock().unwrap_or_else(|e| e.into_inner()).clear();
        put("BRAVIce  ...".to_owned());
    } else {
        super::hide_corner();
    }
}

/// larp's F9 panel took the corner: the reader steps aside.
pub(crate) fn step_aside() {
    ON.store(false, Ordering::Release);
}

/// The meter's figures of the second just counted: frames per second, milliseconds a frame, the
/// card's busy share in percent (if known), and its memory in use and budget in bytes (if known).
/// The processor's share and the process's memory are read here, once a second.
pub(crate) fn second(fps: f64, ms: f64, busy: Option<f64>, memory: Option<(u64, u64)>) {
    if !on() {
        return;
    }
    let shown = match crate::dlssfg::generated_each() {
        0 => None,
        each => Some(fps * f64::from(each + 1)),
    };
    let figures = Figures { fps, shown, ms, cpu: process::cpu_percent(), busy, ram: process::memory_bytes(), memory };
    put(line(&figures));
}

/// What the line says.
struct Figures {
    /// The title's frames a second, and the frames shown a second with frame generation on.
    fps: f64,
    shown: Option<f64>,
    ms: f64,
    /// The process's share of all the processors, in percent.
    cpu: Option<f64>,
    busy: Option<f64>,
    /// The process's memory in use (its working set), in bytes.
    ram: Option<u64>,
    memory: Option<(u64, u64)>,
}

/// The reader's text.
fn line(f: &Figures) -> String {
    let gb = |b: u64| b as f64 / f64::from(1u32 << 30);
    let mut text = format!("{:.0} FPS", f.fps);
    if let Some(shown) = f.shown.filter(|s| s.is_finite()) {
        text.push_str(&format!(" (FG {shown:.0})"));
    }
    text.push_str(&format!("  {:.1} ms", f.ms));
    if let Some(cpu) = f.cpu.filter(|c| c.is_finite()) {
        text.push_str(&format!("  CPU {cpu:.0}%"));
    }
    if let Some(busy) = f.busy.filter(|b| b.is_finite()) {
        text.push_str(&format!("  GPU {busy:.0}%"));
    }
    if let Some(ram) = f.ram.filter(|&r| r > 0) {
        text.push_str(&format!("  RAM {:.1} GB", gb(ram)));
    }
    if let Some((used, budget)) = f.memory.filter(|m| m.1 > 0) {
        text.push_str(&format!("  VRAM {:.1}/{:.1} GB", gb(used), gb(budget)));
    }
    text
}

/// The process's processor share and memory, from Windows, once a second.
mod process {
    use std::sync::Mutex;
    use std::time::Instant;

    #[repr(C)]
    #[derive(Default, Clone, Copy)]
    struct FileTime {
        low: u32,
        high: u32,
    }

    #[repr(C)]
    #[derive(Default)]
    struct MemoryCounters {
        cb: u32,
        page_fault_count: u32,
        peak_working_set_size: usize,
        working_set_size: usize,
        quota_peak_paged_pool_usage: usize,
        quota_paged_pool_usage: usize,
        quota_peak_non_paged_pool_usage: usize,
        quota_non_paged_pool_usage: usize,
        pagefile_usage: usize,
        peak_pagefile_usage: usize,
    }

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetCurrentProcess() -> isize;
        fn GetProcessTimes(process: isize, creation: *mut FileTime, exit: *mut FileTime, kernel: *mut FileTime, user: *mut FileTime) -> i32;
        fn K32GetProcessMemoryInfo(process: isize, counters: *mut MemoryCounters, cb: u32) -> i32;
    }

    /// The processor time used so far (100 ns units) and when it was read.
    static LAST: Mutex<Option<(u64, Instant)>> = Mutex::new(None);

    fn used() -> Option<u64> {
        let (mut c, mut e, mut k, mut u) = (FileTime::default(), FileTime::default(), FileTime::default(), FileTime::default());
        // SAFETY: our own process's pseudo handle and four times of ours to fill.
        let ok = unsafe { GetProcessTimes(GetCurrentProcess(), &mut c, &mut e, &mut k, &mut u) };
        let n = |t: FileTime| u64::from(t.high) << 32 | u64::from(t.low);
        (ok != 0).then(|| n(k) + n(u))
    }

    /// The share of all the processors the process used since the last call, in percent (none the
    /// first time).
    pub(super) fn cpu_percent() -> Option<f64> {
        let now = (used()?, Instant::now());
        let was = LAST.lock().unwrap_or_else(|e| e.into_inner()).replace(now)?;
        let wall = now.1.duration_since(was.1).as_secs_f64();
        let cores = std::thread::available_parallelism().map_or(1, |n| n.get()) as f64;
        (wall > 0.05).then(|| (now.0.saturating_sub(was.0) as f64 / 1e7 / wall / cores * 100.0).clamp(0.0, 100.0))
    }

    /// The process's working set, in bytes.
    pub(super) fn memory_bytes() -> Option<u64> {
        let mut m = MemoryCounters { cb: size_of::<MemoryCounters>() as u32, ..Default::default() };
        // SAFETY: our own process's pseudo handle and a counters record of ours, its size given.
        let ok = unsafe { K32GetProcessMemoryInfo(GetCurrentProcess(), &mut m, m.cb) };
        (ok != 0).then_some(m.working_set_size as u64)
    }
}

/// Lays the line out and shows it, unless it is the one shown.
fn put(text: String) {
    {
        let mut last = LAST.lock().unwrap_or_else(|e| e.into_inner());
        if *last == text {
            return;
        }
        last.clone_from(&text);
    }
    let columns = larp_core::i18n::display_width(&text) as u16;
    let panel = Panel {
        columns,
        rows: vec![Row { band: Band::Plain, spans: vec![Span { column: 0, text, tone: Tone::Value }] }],
    };
    // (Hidden in between: not shown again.)
    if on() {
        super::show_in_corner(panel);
    }
}

#[cfg(test)]
mod tests {
    use super::{Figures, line};

    fn figures(fps: f64, ms: f64, busy: Option<f64>, memory: Option<(u64, u64)>) -> Figures {
        Figures { fps, shown: None, ms, cpu: None, busy, ram: None, memory }
    }

    #[test]
    fn the_line_names_what_is_known_and_leaves_out_what_is_not() {
        assert_eq!(line(&figures(59.6, 16.78, Some(71.2), Some((5_600 << 20, 6_656 << 20)))), "60 FPS  16.8 ms  GPU 71%  VRAM 5.5/6.5 GB");
        assert_eq!(line(&figures(10.0, 100.0, None, None)), "10 FPS  100.0 ms");
        assert_eq!(line(&figures(10.0, 100.0, Some(f64::NAN), Some((1, 0)))), "10 FPS  100.0 ms");
        let all = Figures { shown: Some(119.2), cpu: Some(43.6), ram: Some(6_246 << 20), ..figures(59.6, 16.78, Some(71.2), Some((5_600 << 20, 6_656 << 20))) };
        assert_eq!(line(&all), "60 FPS (FG 119)  16.8 ms  CPU 44%  GPU 71%  RAM 6.1 GB  VRAM 5.5/6.5 GB");
    }
}
