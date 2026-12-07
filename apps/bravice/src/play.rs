//! `bravice play`, and `bravice` started with no command at all (a double
//! click): the title with the settings this fork plays with, so that the
//! program alone, put beside the title's `game_scarlett_master.exe`, is all
//! there is to start. What `scripts\play-foxhound.ps1` does, built in.
//!
//! Nothing is written beside the program or into the title's folder: the
//! settings the F1 menu saves (`bravice-settings.txt`), the logs and NVIDIA's
//! files are kept under `%LOCALAPPDATA%\bravice`, where the caches and the
//! saves already are.
//!
//! NVIDIA's DLSS and frame generation files are NVIDIA's and are not part of
//! this program. Where they are missing, the first start asks once whether to
//! fetch them from NVIDIA's own GitHub (`bravice get-dlss` does it later);
//! without them the title runs with its own upscaling.
//!
//! AMD's FSR 3 frame generation files are AMD's, likewise: on a card without
//! DLSS Frame Generation (or with FSR 3 chosen in F1) the first start asks
//! once whether to fetch them from AMD's own GitHub (`bravice get-fsr`).
//!
//! The one thing that goes beside the program: on a PC whose Direct3D 12 runs
//! no shader model 6.6 (Windows 10's own stops at 6.5), Microsoft's newer
//! runtime, `D3D12\D3D12Core.dll` from Microsoft's NuGet package, after asking
//! (`bravice get-d3d12`). Windows loads it only from there (main.rs).
//!
//! MFG Unlocker, someone else's mod that unlocks DLSS Frame Generation on RTX
//! 20 and 30 cards, is an option (F1, MFG UNLOCKER; off by default, asked once
//! on such a card): on, it is fetched from its author's GitHub release into
//! `%LOCALAPPDATA%\bravice\mfg-unlocker` and loaded by this program at the
//! start (`bravice get-mfg` fetches it by hand). It writes its own logs and
//! settings beside the program.

use std::collections::BTreeMap;
use std::io::{IsTerminal, Write};
use std::path::{Path, PathBuf};

use anyhow::{Context, Result};

/// The title's executable, looked for beside this program.
const GAME: &str = "game_scarlett_master.exe";

/// `scripts\get-nvidia-sdks.ps1`, run by Windows PowerShell.
const FETCH: &str = include_str!("../../../scripts/get-nvidia-sdks.ps1");

/// `scripts\get-amd-fsr.ps1`, run by Windows PowerShell.
const FETCH_FSR: &str = include_str!("../../../scripts/get-amd-fsr.ps1");

/// `scripts\get-d3d12.ps1`, run by Windows PowerShell.
const FETCH_D3D12: &str = include_str!("../../../scripts/get-d3d12.ps1");

/// The two AMD files FSR 3 frame generation loads.
const FSR_FILES: [&str; 2] = ["amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll"];

/// Whether to spend helper threads translating the title's command lists.
/// On <=12 logical CPUs, the 6C/12T Ryzen 5 3600 test improved dense cutscenes
/// with this off; queued presents and late wait provide CPU/GPU overlap instead.
fn thin_translation_default(logical_processors: usize) -> &'static str {
    if logical_processors <= 12 { "0" } else { "1" }
}

/// The settings the title is started with (`scripts\play-foxhound.ps1` has
/// the same, with what each is for).
const SETTINGS: &[(&str, &str)] = &[
    // Submission and copy machinery
    // Queue the next present while the GPU is processing the previous one.
    // This trades one frame of input latency for CPU/GPU overlap.
    ("BRAVICE_ASYNC_SUBMIT", "1"),
    ("BRAVICE_SUBMIT_FRAMES", "2"),
    ("BRAVICE_LATE_WAIT", "3"),
    ("BRAVICE_JOIN_PARTS", "8"),
    ("BRAVICE_RELAY", "2"),
    ("BRAVICE_RELAY_COPY", "1"),
    ("BRAVICE_WIDE_BACK", "1"),
    ("BRAVICE_CARD_REHASH_RUNS", "1"),
    ("BRAVICE_JOIN_COPIES", "1"),
    ("BRAVICE_CARD_STEPS", "2"),
    ("BRAVICE_CARD_AWAKE", "1"),
    ("BRAVICE_CARD_BUFFERS_MIN_KB", "64"),
    // Do not speculatively charge unused tail records against the per-list draw budget.
    // The clamp window could suppress later foliage and shadow draws after a plausible stale record.
    // Keep batching of actual submitted records enabled below.
    ("BRAVICE_INDIRECT_WINDOW", "0"),
    ("BRAVICE_INDIRECT_BATCH", "2"),
    ("BRAVICE_UPLOAD_AHEAD", "1"),
    ("BRAVICE_SHOW_AFTER", "1"),
    // Keep the previous same-dimension texture visible until its replacement upload completes.
    // Foxhound recorded 2,875 slots reading zeros (black) during movement with the narrower mode.
    ("BRAVICE_KEEP_SHOWN", "2"),
    ("BRAVICE_MAP_THREADS", "1"),
    // Keep per-copy descriptor span bounds incrementally instead of rebuilding them from every slot.
    // ProjectLeonida/mandy measured -4.8 ms median walking and -3.7 ms driving on RX 6800.
    ("BRAVICE_INDEX_HEAP_SPANS", "1"),
    // Cache successful host-window lookups while mapping tables remain unchanged; fine-grained/tail windows opt out.
    ("BRAVICE_QUICK_FIND_WINDOWS", "1"),
    // A frame's texture passes within 8 ms together; helpers woken at each submission's start
    // (foxhound 0.2.0-pre.4, from its PR #13; its launcher sets 8 and 1)
    ("BRAVICE_TEXSPK_PASS_MS", "8"),
    ("BRAVICE_PASSES_HOT", "1"),
    // The layer's threads a frame waits for, above normal priority (foxhound: cutscene worst second 74.8 -> 63.8 ms)
    ("BRAVICE_HELPER_PRIORITY", "1"),
    // Let Windows place game threads instead of inheriting console core-number affinity (upstream PR 3635).
    ("BRAVICE_TITLE_AFFINITY", "ignore"),
    // Shader writes into big write-combined copies stay on the card
    ("BRAVICE_WC_NO_BACK", "1"),
    ("BRAVICE_WC_NO_BACK_MIN_KB", "1024"),
    // The per-range generation journal now invalidates only affected pages; reuse unchanged-range answers.
    // The latest RTX 5060 trace had 3,755 memo hits but forced 1,534 full scans with this disabled.
    ("BRAVICE_LOOK_MEMO", "1"),
    // The title's page-mapping copies kept without Windows views
    ("BRAVICE_SOFT_VIEWS", "copies"),
    // Textures
    ("BRAVICE_TEXTURE_POOL", "1"),
    ("BRAVICE_RIPE_BLOCKS", "0"),
    ("BRAVICE_TEXTURE_NO_WAIT", "1"),
    // Large bindless backlogs get a faster drain; residency and commit limits still apply.
    ("BRAVICE_TEXTURE_CATCHUP", "1"),
    ("BRAVICE_TEXTURE_STAGE_MS", "16"),
    // Revisit streamed slots that are still waiting for mapped pages at a bounded cadence.
    ("BRAVICE_TEXTURE_LOOK_MS", "350"),
    // On-demand mip levels made the 8 GiB RTX picture black in the 2026-12-01 A/B.
    ("BRAVICE_LEVELS_ON_DEMAND", "0"),
    ("BRAVICE_PRELUDE_UPLOADS", "1"),
    ("BRAVICE_SHOW_NEW_LATER", "1"),
    ("BRAVICE_POOL_SMALL", "0"),
    ("BRAVICE_TABLED_REREAD", "1"),
    ("BRAVICE_QUEUE_HOST_TEXTURES", "0"),
    // Descriptor heaps' records
    ("BRAVICE_HEAP_SYNC_FIRST", "1"),
    ("BRAVICE_SYNC_IN_PLACE", "1"),
    ("BRAVICE_SPANS_QUICK", "1"),
    // The current 8 GiB run changes ~276 descriptor pages per frame; use the larger 8-page/256-record batches to cut task and scratch-allocation overhead.
    ("BRAVICE_SYNC_FINE", "0"),
    ("BRAVICE_HEAP_SYNC_AT_SUBMIT", "1"),
    ("BRAVICE_OPT_VIEW_MIRROR", "1"),
    ("BRAVICE_FAST_HEAP_TABLES", "1"),
    // Light without the title's ray tracing
    // The Foxhound low-light A/B lifted dim-room surfaces without changing material texture data.
    ("BRAVICE_AMBIENT", "1.0"),
    ("BRAVICE_AMBIENT_AIR", "1.5"),
    ("BRAVICE_AMBIENT_SHADE", "0.6"),
    ("BRAVICE_AMBIENT_SPECULAR", "1"),
    // Pixel programs keep the console's early depth test
    ("BRAVICE_EARLY_DEPTH", "1"),
    // Left out: the decal heap's defragmentation and the heat-haze pass
    ("BRAVICE_LEAVE_OUT", "02384a60fda6f2d0,731a39171b568298"),
    // Pipelines the title makes are written down, for `bravice warm`
    ("BRAVICE_PIPELINE_BOOK", "1"),
    // Memory stack (skornuta): texture slots left unused are given back, old command allocators
    // are taken anew, small buffers share card memory (off since .8; on again 2026-11-28)
    ("BRAVICE_SLOT_EVICT", "1"),
    ("BRAVICE_ALLOCATOR_TRIM", "1"),
    ("BRAVICE_BUDGET_PACK", "1"),
];

/// Path settings a start keeps from its surroundings; every other
/// `BRAVICE_...` variable is cleared before the settings are put in (a
/// restart from the menu inherits the last run's).
///
/// `BRAVICE_HOME` and `BRAVICE_ADAPTER` are read again after the clearing:
/// the cache and save folders (`Config::load` in `run`), the restart the F1
/// menu or the warm-up starts (which inherits this environment), and the
/// card the host device is made on. Cleared, the caches and saves went to
/// `%LOCALAPPDATA%` with `BRAVICE_HOME` set (#472), and a named card was
/// passed over for the one with the most memory.
const KEPT: &[&str] = &[
    "BRAVICE_HOME",
    "BRAVICE_ADAPTER",
    "BRAVICE_CONFIG",
    "BRAVICE_GAME_DIR",
    "BRAVICE_CACHE_DIR",
    "BRAVICE_DATA_DIR",
    "BRAVICE_STREAMLINE_DIR",
    "BRAVICE_FIDELITYFX_DIR",
    "BRAVICE_LOG",
];

const FG_TYPES: [&str; 3] = ["auto", "dlss", "fsr"];
/// The default mouse and keyboard bindings, written beside the settings on first use.
const MNK_BINDINGS: &str = include_str!("../../../bindings.ini");

const RESOLUTIONS: [&str; 3] = ["1440", "1080to1440", "4k"];
const DLSS_MODES: [&str; 5] = ["off", "dlaa", "quality", "balanced", "performance"];
/// The Series S scene heights the F1 menu offers and the DLSS mode of each: the picture
/// is 1920x1080, the scene that mode's share of it (720: the game's own size, and what
/// it stays at without DLSS: the title's own FidelityFX path from 540 stopped it at the
/// start, 0xc0000094, a division by zero in the title, 2026-11-28).
const S_SIZES: [(&str, &str); 4] = [("1080", "dlaa"), ("720", "quality"), ("626", "balanced"), ("540", "performance")];

#[derive(clap::Args, Clone, Debug)]
pub(crate) struct Play {
    /// The title's executable. Without it: `game_scarlett_master.exe` beside
    /// this program, else in the current folder.
    exe: Option<PathBuf>,
    /// The Series S profile (1280x720 inside: faster, softer).
    #[arg(long)]
    series_s: bool,
    /// 1440: output and scene 2560x1440; 1080to1440: scene 1920x1080
    /// upscaled by the title; 4k: the stock 3840x2160 output.
    #[arg(long, default_value = "1440", value_parser = RESOLUTIONS)]
    res: String,
    /// DLSS in place of the title's upscaling (needs NVIDIA's files).
    #[arg(long, default_value = "quality", value_parser = DLSS_MODES)]
    dlss: String,
    /// DLSS frame generation on from the start: frames shown for each one
    /// rendered, 2 to 6. Without it, it is off (see `--framegen-ready`).
    #[arg(long, value_parser = clap::value_parser!(u32).range(2..=6))]
    framegen: Option<u32>,
    /// Frame generation made ready but off at the start, so that the F1 menu
    /// switches it while playing. Not by default: ready but off, frames go
    /// through Streamline's swap chain, which held an RTX 5070 Ti's first
    /// playable part at 14 a second (20 without).
    #[arg(long)]
    framegen_ready: bool,
    /// (The default now; still taken.)
    #[arg(long)]
    no_framegen_ready: bool,
    /// Which frame generation: auto (DLSS frame generation where the card has
    /// it, RTX 40 and later, else AMD FSR 3), dlss, or fsr (2X at most). FSR 3
    /// needs AMD's FidelityFX DLLs (`BRAVICE_FIDELITYFX_DIR`, else a
    /// `fidelityfx` folder beside this program) and, on Series X, DLSS.
    #[arg(long, default_value = "auto", value_parser = FG_TYPES)]
    fg_type: String,
    /// Frames a second at most (30: the title's own rate; 1000: no cap).
    #[arg(long, default_value_t = 1000, value_parser = clap::value_parser!(u32).range(1..=1000))]
    fps: u32,
    /// Add or override a switch, as often as needed: `--set BRAVICE_X=1`.
    #[arg(long = "set", value_name = "NAME=VALUE")]
    more: Vec<String>,
    /// Make every shader before the title starts (`bravice preload`, as the
    /// F1 menu's "PRELOAD SHADERS" does): a while, maybe long.
    #[arg(long)]
    pub(crate) preload: bool,
}

/// What a preload is, said before it begins.
pub(crate) fn explain_preload() {
    println!();
    println!("Preloading shaders: every shader of the title is translated, then the pipelines the game");
    println!("made in earlier runs are built, and those it needs while loading are stored where it loads");
    println!("them from at the start, so it does not stop to make them while you play.");
    println!("This takes a while, and possibly a long time, depending on your hardware (CPU above all).");
    println!("What is done is kept: stopped (close this window), the next preload goes on from there.");
    println!("A later update of this build, or a new graphics driver, may need a new preload.");
    println!();
}

/// Runs `bravice preload` over the title's folder with this start's settings
/// (the translations depend on them), then lets the start go on, whatever came of it.
pub(crate) fn preload(exe: &Path) {
    let folder = exe.parent().map(Path::to_path_buf).unwrap_or_default();
    let began = std::time::Instant::now();
    let done = std::env::current_exe().and_then(|program| {
        std::process::Command::new(program)
            .arg("preload")
            .arg(&folder)
            // Its own lines in this window; the start's log is the title's.
            .env_remove("BRAVICE_LOG_FILE")
            .status()
    });
    let minutes = began.elapsed().as_secs_f64() / 60.0;
    match done {
        Ok(s) if s.success() => println!("Shaders preloaded in {minutes:.1} min. Starting the game."),
        Ok(s) => println!("The preload stopped ({s}) after {minutes:.1} min; what it did is kept. Starting the game."),
        Err(e) => println!("The preload did not start ({e}). Starting the game."),
    }
}

/// `%LOCALAPPDATA%\bravice`, or the folder `BRAVICE_HOME` names.
fn home() -> Result<PathBuf> {
    if let Some(home) = bravice_core::config::home_override() {
        return Ok(home);
    }
    let base = std::env::var_os("LOCALAPPDATA").context("no %LOCALAPPDATA% to keep settings and logs in")?;
    Ok(PathBuf::from(base).join("bravice"))
}

/// The mouse and keyboard bindings, `bindings.ini` in [`home`], written with the defaults the
/// first time; `None` if it cannot be.
pub(crate) fn mnk_bindings() -> Option<PathBuf> {
    let home = home().ok()?;
    let file = home.join("bindings.ini");
    if !file.is_file() {
        let _ = std::fs::create_dir_all(&home);
        let _ = std::fs::write(&file, MNK_BINDINGS);
    }
    file.is_file().then_some(file)
}

/// Whether a start with these switches needs [`mnk_bindings`] named for it: mouse and keyboard
/// asked for (`BRAVICE_MNK=1`) and no bindings file named already.
pub(crate) fn wants_mnk_bindings(mnk: Option<&std::ffi::OsStr>, bindings: Option<&std::ffi::OsStr>) -> bool {
    mnk.is_some_and(|v| v == "1") && bindings.is_none_or(|b| b.is_empty())
}

/// Where `bravice get-dlss` puts NVIDIA's files.
fn nvidia_home() -> Result<PathBuf> {
    Ok(home()?.join("nvidia-sdk"))
}

fn has_streamline(dir: &Path) -> bool {
    dir.join("sl.interposer.dll").is_file()
}

/// The folder with NVIDIA's files: the one `BRAVICE_STREAMLINE_DIR` names,
/// where `get-dlss` puts them, or beside this program (a repository's
/// `nvidia-sdk`, or the files themselves).
fn streamline_dir(here: &Path) -> Option<PathBuf> {
    let named = std::env::var_os("BRAVICE_STREAMLINE_DIR").filter(|v| !v.is_empty()).map(PathBuf::from);
    let ours = nvidia_home().ok().map(|d| d.join("Streamline").join("bin").join("x64"));
    let beside = [here.join("nvidia-sdk").join("Streamline").join("bin").join("x64"), here.to_path_buf()];
    named.into_iter().chain(ours).chain(beside).find(|d| has_streamline(d))
}

/// Where `bravice get-fsr` puts AMD's files.
fn amd_home() -> Result<PathBuf> {
    Ok(home()?.join("amd-fidelityfx"))
}

fn has_fsr(dir: &Path) -> bool {
    FSR_FILES.iter().all(|f| dir.join(f).is_file())
}

/// The folder with AMD's FSR 3 files: the one `BRAVICE_FIDELITYFX_DIR` names,
/// where `get-fsr` puts them, or beside this program (a `fidelityfx` folder,
/// a repository's `amd-sdk`, or the files themselves).
fn fidelityfx_dir(here: &Path) -> Option<PathBuf> {
    let named = std::env::var_os("BRAVICE_FIDELITYFX_DIR").filter(|v| !v.is_empty()).map(PathBuf::from);
    let ours = amd_home().ok();
    let beside = [here.join("fidelityfx"), here.join("amd-sdk").join("FidelityFX").join("bin"), here.to_path_buf()];
    named.into_iter().chain(ours).chain(beside).find(|d| has_fsr(d))
}

/// The lines `NAME=value` of the menu's file.
fn parse_menu(text: &str) -> Vec<(String, String)> {
    text.lines()
        .filter_map(|l| l.split_once('='))
        .map(|(k, v)| (k.trim().to_owned(), v.trim().to_owned()))
        .filter(|(k, _)| {
            k.starts_with("BRAVICE_") && k.bytes().all(|b| b.is_ascii_uppercase() || b.is_ascii_digit() || b == b'_')
        })
        .collect()
}

/// The settings of a start and whether it is the Series S profile: the
/// options, what the menu saved over them (`menu`), `--set` over both.
/// `streamline`: the folder with NVIDIA's files, if there is one.
fn settings(o: &Play, menu: &[(String, String)], streamline: Option<&Path>) -> (BTreeMap<String, String>, bool) {
    let saved = |k: &str| menu.iter().rev().find(|(n, _)| n == k).map(|(_, v)| v.as_str());
    let series_s = saved("BRAVICE_MENU_CONSOLE").map_or(o.series_s, |c| c == "series-s");
    let res = saved("BRAVICE_MENU_RES").filter(|r| RESOLUTIONS.contains(r)).unwrap_or(&o.res);
    let mut dlss = saved("BRAVICE_MENU_DLSS").filter(|d| DLSS_MODES.contains(d)).unwrap_or(&o.dlss);
    // Series S picture: the scene's size, which with DLSS on is its mode (the menu keeps the
    // two matched); not saved yet, it is the DLSS mode's.
    let s_res = saved("BRAVICE_MENU_S_RES")
        .and_then(|r| S_SIZES.iter().find(|(h, _)| *h == r))
        .or_else(|| S_SIZES.iter().find(|(_, m)| *m == dlss))
        .map_or("720", |(h, _)| *h);
    if series_s
        && dlss != "off"
        && let Some((_, mode)) = S_SIZES.iter().find(|(h, _)| *h == s_res)
    {
        dlss = *mode;
    }
    // 0: off; 2 to 6: that many frames shown for each one rendered (1, from an older file: 2).
    let (mut framegen, mut times) = (o.framegen.is_some(), o.framegen.unwrap_or(2));
    if let Some(saved) = saved("BRAVICE_MENU_FRAMEGEN") {
        let n = saved.parse::<u32>().ok().filter(|n| (1..=6).contains(n));
        framegen = n.is_some();
        if let Some(n) = n.filter(|n| *n >= 2) {
            times = n;
        }
    }
    let fg_type = saved("BRAVICE_MENU_FG_TYPE").filter(|t| FG_TYPES.contains(t)).unwrap_or(&o.fg_type);
    let fps = saved("BRAVICE_MENU_FPS")
        .and_then(|f| f.parse::<u32>().ok())
        .filter(|f| (1..=1000).contains(f))
        .unwrap_or(o.fps);

    fn set_value(s: &mut BTreeMap<String, String>, key: &str, value: &str) {
        drop(s.insert(key.to_owned(), value.to_owned()));
    }

    let mut s: BTreeMap<String, String> = SETTINGS.iter().map(|(k, v)| ((*k).to_owned(), (*v).to_owned())).collect();
    if !series_s {
        match res {
            "1440" => set_value(&mut s, "BRAVICE_NATIVE_1440P", "1"),
            "1080to1440" => set_value(&mut s, "BRAVICE_RENDER_1080P", "1"),
            _ => {}
        }
    }
    let (mut dlss_on, mut framegen_x) = (false, None);
    if dlss != "off"
        && let Some(dir) = streamline
    {
        dlss_on = true;
        set_value(&mut s, "BRAVICE_DLSS", "1");
        set_value(&mut s, "BRAVICE_DLSS_MODE", dlss);
        set_value(&mut s, "BRAVICE_STREAMLINE_DIR", &dir.to_string_lossy());
        if framegen {
            framegen_x = Some(times);
        } else if o.framegen_ready && !o.no_framegen_ready {
            framegen_x = Some(0); // ready, off
        }
        if let Some(x) = framegen_x {
            set_value(&mut s, "BRAVICE_FRAMEGEN", "1");
            set_value(&mut s, "BRAVICE_FRAMEGEN_X", &x.to_string());
            // Frame generation takes 1.5 to 2 GB of the card's memory, which the layer
            // otherwise fills with textures: on from the start it is left a fifth of the
            // budget; ready but off, a little less is held back.
            set_value(&mut s, "BRAVICE_TEXTURE_ROOM_PERCENT", if framegen { "80" } else { "88" });
        }
    }
    // AMD FSR 3 frame generation, made ready as DLSS frame generation is: auto, the layer uses
    // it only where DLSS frame generation does not run; fsr, DLSS frame generation is not asked.
    // The layer checks the files and the card and says at the start what runs and why not.
    // Only with DLSS on: it never runs without DLSS's upscaling, and made ready without it (the
    // title's FidelityFX then left with AMD's files) the title stopped during the boot screens
    // (0x80000003 at +0x2219650, or exit code 3; #331, #459: --no-framegen-ready avoided it).
    if dlss_on && fg_type != "dlss" && (framegen || o.framegen_ready && !o.no_framegen_ready) {
        set_value(&mut s, "BRAVICE_FSR_FRAMEGEN", "1");
        if fg_type == "fsr" {
            s.remove("BRAVICE_FRAMEGEN");
        }
        let x = *framegen_x.get_or_insert(if framegen { times } else { 0 });
        set_value(&mut s, "BRAVICE_FRAMEGEN_X", &x.to_string());
        if !s.contains_key("BRAVICE_TEXTURE_ROOM_PERCENT") {
            s.insert("BRAVICE_TEXTURE_ROOM_PERCENT".to_owned(), if framegen { "80" } else { "86" }.to_owned());
        }
    }
    // Match scripts/play-foxhound.ps1: keep extra local VRAM headroom for
    // Streamline when DLSS is selected, with a larger margin for active FG.
    if dlss_on {
        set_value(&mut s, "BRAVICE_CARD_BUFFER_BUDGET_PERCENT", if framegen { "88" } else { "90" });
    }
    set_value(&mut s, "BRAVICE_FRAME_INTERVAL_US", &(1_000_000.0 / f64::from(fps)).round().to_string());
    for (k, v) in menu.iter().filter(|(k, _)| !k.starts_with("BRAVICE_MENU_")) {
        if v.is_empty() {
            s.remove(k);
        } else {
            s.insert(k.clone(), v.clone());
        }
    }
    // Keep list-translation workers off on <=12 logical CPUs: the 6C/12T Ryzen 5 3600
    // cutscene A/B gained FPS with THIN disabled, as its workers competed with game threads.
    let logical_processors = std::thread::available_parallelism().map_or(1, |n| n.get());
    set_value(&mut s, "BRAVICE_THIN", thin_translation_default(logical_processors));

    // A saved 82% texture cap blocked new uploads in the dense RTX 5060 scene. DLSS-only
    // uses 86% (14% remains for Streamline and transient targets); active FG uses 80%.
    // Without DLSS, keep the adapter's adaptive line rather than pinning a percentage.
    if dlss_on {
        set_value(&mut s, "BRAVICE_TEXTURE_ROOM_PERCENT", if framegen { "80" } else { "86" });
        if !framegen {
            set_value(&mut s, "BRAVICE_STREAMLINE_PRESENT", "1");
            // On the NVIDIA DLSS path, hand descriptor-slot writes to the sender after heap sync.
            set_value(&mut s, "BRAVICE_OFF_LINE", "1");
        }
    } else {
        s.remove("BRAVICE_TEXTURE_ROOM_PERCENT");
        s.remove("BRAVICE_STREAMLINE_PRESENT");
        s.remove("BRAVICE_OFF_LINE");
    }
    // Series S targets level off near 1.2 GiB; the 3 GiB Series X reserve otherwise
    // held 1.9-2.9 GiB for targets that never arrived during the opening cutscene.
    // Release the 1.5 GiB reserve after target allocation settles for 8 seconds.
    if series_s {
        set_value(&mut s, "BRAVICE_CARD_ROOM_FOR_TARGETS_MB", "1536");
        set_value(&mut s, "BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS", "8000");
    } else {
        s.remove("BRAVICE_CARD_ROOM_FOR_TARGETS_MB");
        s.remove("BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS");
    }

    // A saved F1 file is allowed to change visual/gameplay choices, not silently downgrade
    // the cutscene submission profile. The 2026-12-05 log showed stage 2 even though this
    // build selects stage 3, leaving the GPU idle behind the submitting thread.
    set_value(&mut s, "BRAVICE_LATE_WAIT", "3");
    set_value(&mut s, "BRAVICE_SUBMIT_FRAMES", "2");

    // Reapply memory policy after saved settings: the Series S target reserve and buffer-copy
    // ceiling otherwise could be restored to larger Series X / old values.
    // On 8 GiB cards without frame generation, let the texture queue use 88% of the
    // DXGI budget (12% remains outside it for driver/OS and transient allocations).
    if dlss_on {
        set_value(&mut s, "BRAVICE_CARD_BUFFER_BUDGET_PERCENT", if framegen { "88" } else { "90" });
        if !framegen {
            set_value(&mut s, "BRAVICE_STREAMLINE_PRESENT", "1");
            set_value(&mut s, "BRAVICE_OFF_LINE", "1");
        }
    } else {
        s.remove("BRAVICE_CARD_BUFFER_BUDGET_PERCENT");
        s.remove("BRAVICE_STREAMLINE_PRESENT");
        s.remove("BRAVICE_OFF_LINE");
    }
    if series_s {
        set_value(&mut s, "BRAVICE_CARD_ROOM_FOR_TARGETS_MB", "1536");
        set_value(&mut s, "BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS", "8000");
    } else {
        s.remove("BRAVICE_CARD_ROOM_FOR_TARGETS_MB");
        s.remove("BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS");
    }

    // The catch-up multiplier only kicks in once >=1024 texture slots are due. Admission still
    // checks available commit and staging pressure before doing speculative work.
    set_value(&mut s, "BRAVICE_TEXTURE_CATCHUP", "1");
    // Ignore stale saved "auto" values: on-demand mip levels produced black output on 8 GiB.
    set_value(&mut s, "BRAVICE_LEVELS_ON_DEMAND", "0");

    for (k, v) in o.more.iter().filter_map(|m| m.split_once('=')) {
        s.insert(k.trim().to_owned(), v.trim().to_owned());
    }
    // These are performance invariants, not launcher preferences. Apply them after
    // both the F1 file and --set so an old profile cannot silently disable them.
    set_value(&mut s, "BRAVICE_LOOK_MEMO", "1");
    // Batch no-op copy checks per flush: inspect each range once, then read the write journal once.
    // This removes repeated journal-lock traffic from thousands of unchanged refresh candidates.
    set_value(&mut s, "BRAVICE_NEW_BATCH", "1");
    set_value(&mut s, "BRAVICE_SUBMIT_SPLIT", "1");
    // Desktop scheduling avoids inheriting the title's console core-number affinity on SMT PCs.
    set_value(&mut s, "BRAVICE_TITLE_AFFINITY", "ignore");
    // BRAVICE_INPLACE=2 assumes no overlapping flights and is incompatible with late wait.
    if s.get("BRAVICE_LATE_WAIT").and_then(|v| v.parse::<u8>().ok()).is_some_and(|n| n > 0)
        && s.get("BRAVICE_INPLACE").is_some_and(|v| v == "2")
    {
        s.remove("BRAVICE_INPLACE");
    }
    // For the menu: what it shows as the current choices.
    let mut set = |k: &str, v: &str| drop(s.insert(k.to_owned(), v.to_owned()));
    set("BRAVICE_MENU_CONSOLE", if series_s { "series-s" } else { "series-x" });
    set("BRAVICE_MENU_RES", res);
    set("BRAVICE_MENU_S_RES", if dlss_on { s_res } else { "720" });
    set("BRAVICE_MENU_DLSS", if dlss_on { dlss } else { "off" });
    set("BRAVICE_MENU_FRAMEGEN", &framegen_x.unwrap_or(0).to_string());
    set("BRAVICE_MENU_FG_TYPE", fg_type);
    set("BRAVICE_MENU_FPS", &fps.to_string());
    (s, series_s)
}

/// `year-month-day-hour-minute-second` (UTC) of `seconds` since 1970.
fn stamp(seconds: u64) -> String {
    let (days, rest) = (seconds / 86_400, seconds % 86_400);
    // (Howard Hinnant's civil-from-days.)
    let z = days as i64 + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z.rem_euclid(146_097);
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let (day, month) = (doy - (153 * mp + 2) / 5 + 1, if mp < 10 { mp + 3 } else { mp - 9 });
    let year = yoe + era * 400 + i64::from(month <= 2);
    format!("{year:04}{month:02}{day:02}-{:02}{:02}{:02}", rest / 3600, rest % 3600 / 60, rest % 60)
}

/// A new log file's name under `logs`, the ten newest of ours kept. The
/// process id is part of it: two starts in one second (a test beside a
/// player's own start, 2026-11-26) had the same name, and one of them was
/// left without a log.
fn log_file(logs: &Path) -> Result<PathBuf> {
    std::fs::create_dir_all(logs).with_context(|| format!("creating {}", logs.display()))?;
    let mut old: Vec<PathBuf> = std::fs::read_dir(logs)
        .into_iter()
        .flatten()
        .flatten()
        .map(|e| e.path())
        // ("play-": the name before 2026-11-27; it sorts first, so goes first.)
        .filter(|p| p.file_name().is_some_and(|n| n.to_string_lossy().starts_with(LOG_PREFIX) || n.to_string_lossy().starts_with("play-")))
        .collect();
    old.sort();
    for gone in old.iter().rev().skip(9) {
        let _ = std::fs::remove_file(gone);
    }
    let now = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map_or(0, |d| d.as_secs());
    Ok(logs.join(format!("{LOG_PREFIX}{}-{}.log", stamp(now), std::process::id())))
}

/// The start of the built-in launcher's log names (scripts\play-foxhound.ps1's
/// are `bravice-nvidia-<date>-<time>.log`, kept apart from these).
const LOG_PREFIX: &str = "bravice-nvidia-play-";

/// Runs the fetcher: NVIDIA's files from NVIDIA's GitHub into `to`.
fn fetch(to: &Path) -> Result<()> {
    std::fs::create_dir_all(to).with_context(|| format!("creating {}", to.display()))?;
    let script = to.join("get-nvidia-sdks.ps1");
    std::fs::write(&script, FETCH).with_context(|| format!("writing {}", script.display()))?;
    let status = std::process::Command::new("powershell.exe")
        .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File"])
        .arg(&script)
        .arg("-To")
        .arg(to)
        .status()
        .context("starting Windows PowerShell")?;
    let _ = std::fs::remove_file(&script);
    anyhow::ensure!(
        status.success() && has_streamline(&to.join("Streamline").join("bin").join("x64")),
        "NVIDIA's files did not arrive (see above); the title runs without DLSS and frame generation"
    );
    Ok(())
}

/// `bravice get-dlss`.
pub(crate) fn get_dlss() -> Result<()> {
    let to = nvidia_home()?;
    let _ = std::fs::remove_file(to.join("declined"));
    fetch(&to)
}

/// Asks once, at a start without NVIDIA's files, whether to fetch them.
/// `picked`: DLSS was turned on in the F1 menu, which says they are fetched at
/// the next start: they are, without asking, also after an earlier "no"
/// (players who said no and later picked DLSS in F1 saw it turn off again at
/// every start, #514).
fn offer_dlss(picked: bool) {
    let Ok(to) = nvidia_home() else { return };
    if picked {
        println!("DLSS was picked in the F1 menu: fetching NVIDIA's DLSS and frame generation files from");
        println!("github.com/NVIDIA-RTX/Streamline (NVIDIA's own, under NVIDIA's licences; about 70 MB, once).");
        let _ = std::fs::remove_file(to.join("declined"));
        if let Err(e) = fetch(&to) {
            println!("{e:#}");
        }
        return;
    }
    let declined = to.join("declined");
    if declined.exists() || !std::io::stdin().is_terminal() {
        println!("No NVIDIA files: running without DLSS and frame generation (`bravice get-dlss` fetches them).");
        return;
    }
    println!("NVIDIA's DLSS and frame generation files are not on this PC yet. They are NVIDIA's own,");
    println!("under NVIDIA's licences, and come from github.com/NVIDIA-RTX/Streamline (about 70 MB, once).");
    print!("Download them now? [Y/n] ");
    let _ = std::io::stdout().flush();
    let mut answer = String::new();
    let _ = std::io::stdin().read_line(&mut answer);
    if answer.trim().to_ascii_lowercase().starts_with('n') {
        let _ = std::fs::create_dir_all(&to);
        let _ = std::fs::write(&declined, "asked once; `bravice get-dlss` fetches them\r\n");
        println!("Not downloaded. `bravice get-dlss` does it later; the title runs with its own upscaling.");
    } else if let Err(e) = fetch(&to) {
        println!("{e:#}");
    }
}

/// Runs the AMD fetcher: AMD's FSR 3 files from AMD's GitHub into `to`.
fn fetch_fsr(to: &Path) -> Result<()> {
    std::fs::create_dir_all(to).with_context(|| format!("creating {}", to.display()))?;
    let script = to.join("get-amd-fsr.ps1");
    std::fs::write(&script, FETCH_FSR).with_context(|| format!("writing {}", script.display()))?;
    let status = std::process::Command::new("powershell.exe")
        .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File"])
        .arg(&script)
        .arg("-To")
        .arg(to)
        .status()
        .context("starting Windows PowerShell")?;
    let _ = std::fs::remove_file(&script);
    anyhow::ensure!(
        status.success() && has_fsr(to),
        "AMD's files did not arrive (see above); the title runs without FSR 3 frame generation"
    );
    Ok(())
}

/// `bravice get-fsr`.
pub(crate) fn get_fsr() -> Result<()> {
    let to = amd_home()?;
    let _ = std::fs::remove_file(to.join("declined"));
    fetch_fsr(&to)
}

/// Asks once, at a start that would use FSR 3 without AMD's files, whether to fetch them.
fn offer_fsr(card: &str) {
    let Ok(to) = amd_home() else { return };
    let declined = to.join("declined");
    if declined.exists() || !std::io::stdin().is_terminal() {
        println!("No AMD FSR 3 files: frame generation stays off on this card (`bravice get-fsr` fetches them).");
        return;
    }
    if card.is_empty() {
        println!("FSR 3 frame generation is chosen, and AMD's files for it are not on this PC yet.");
    } else {
        println!("This card ({card}) has no DLSS frame generation (it needs an RTX 40 or later), but AMD's");
        println!("FSR 3 frame generation runs on it (2x). AMD's files for it are not on this PC yet.");
    }
    println!("They are AMD's own, under AMD's licence, and come from github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK");
    println!("(about 30 MB, once).");
    print!("Download them now? [Y/n] ");
    let _ = std::io::stdout().flush();
    let mut answer = String::new();
    let _ = std::io::stdin().read_line(&mut answer);
    if answer.trim().to_ascii_lowercase().starts_with('n') {
        let _ = std::fs::create_dir_all(&to);
        let _ = std::fs::write(&declined, "asked once; `bravice get-fsr` fetches them\r\n");
        println!("Not downloaded. `bravice get-fsr` does it later; the title runs without frame generation.");
    } else if let Err(e) = fetch_fsr(&to) {
        println!("{e:#}");
    }
}

/// `scripts\get-mfg-unlocker.ps1`, run by Windows PowerShell.
const FETCH_MFG: &str = include_str!("../../../scripts/get-mfg-unlocker.ps1");

/// The mod's DLL, under its own name: loaded by this program (main.rs, [`load_mfg`]), not by
/// Windows in place of one of its own, so nothing is renamed or put beside the game.
const MFG_DLL: &str = "MFGUnlocker.dll";

/// Where `bravice get-mfg` puts MFG Unlocker.
fn mfg_home() -> Result<PathBuf> {
    Ok(home()?.join("mfg-unlocker"))
}

/// A GeForce RTX of the 20 or 30 series ("NVIDIA GeForce RTX 3080", "... RTX 2060 SUPER"): DLSS
/// runs, DLSS Frame Generation only with MFG Unlocker.
fn older_rtx(name: &str) -> bool {
    let name = name.to_ascii_uppercase();
    let Some(at) = name.find("RTX") else { return false };
    let model: String = name[at + 3..].trim_start().chars().take_while(char::is_ascii_digit).collect();
    model.len() == 4 && (model.starts_with("20") || model.starts_with("30"))
}

/// Runs the fetcher: MFG Unlocker from its author's GitHub release into `to`.
fn fetch_mfg(to: &Path) -> Result<()> {
    std::fs::create_dir_all(to).with_context(|| format!("creating {}", to.display()))?;
    let script = to.join("get-mfg-unlocker.ps1");
    std::fs::write(&script, FETCH_MFG).with_context(|| format!("writing {}", script.display()))?;
    let status = std::process::Command::new("powershell.exe")
        .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File"])
        .arg(&script)
        .arg("-To")
        .arg(to)
        .status()
        .context("starting Windows PowerShell")?;
    let _ = std::fs::remove_file(&script);
    anyhow::ensure!(
        status.success() && to.join(MFG_DLL).is_file(),
        "MFG Unlocker did not arrive (see above); the game runs without it"
    );
    Ok(())
}

/// `bravice get-mfg`: fetches it (F1's MFG UNLOCKER turns it on).
pub(crate) fn get_mfg() -> Result<()> {
    let to = mfg_home()?;
    let _ = std::fs::remove_file(to.join("declined"));
    fetch_mfg(&to)?;
    println!("Turn it on in the game: F1, MFG UNLOCKER, ON (or `bravice play --set BRAVICE_MFG_UNLOCKER=1`).");
    Ok(())
}

/// Asks once, on an RTX 20 or 30 card, whether to turn MFG Unlocker on. No is the default: it is
/// someone else's mod, NVIDIA does not support what it does, and it was not tested here.
/// `true`: turned on (saved in `menu_file`, as the F1 menu would).
fn offer_mfg(card: &str, menu_file: &Path) -> bool {
    let Ok(to) = mfg_home() else { return false };
    let declined = to.join("declined");
    if declined.exists() || !std::io::stdin().is_terminal() {
        return false;
    }
    println!("This card ({card}) runs DLSS, but NVIDIA's DLSS frame generation only on RTX 40 and later.");
    println!("MFG Unlocker, someone else's mod (github.com/dashdogy/MFG-Unlocker, MIT licence, about 5 MB),");
    println!("unlocks it on RTX 20 and 30 cards. NVIDIA does not support that, and it was not tested with");
    println!("this game. On, it is downloaded now and at every start loaded by bravice.exe; F1, MFG UNLOCKER");
    println!("turns it off again. Off, the game uses AMD's FSR 3 frame generation (2x) on this card.");
    print!("Turn MFG Unlocker on? [y/N] ");
    let _ = std::io::stdout().flush();
    let mut answer = String::new();
    let _ = std::io::stdin().read_line(&mut answer);
    let _ = std::fs::create_dir_all(&to);
    if !answer.trim().to_ascii_lowercase().starts_with('y') {
        let _ = std::fs::write(&declined, "asked once; F1, MFG UNLOCKER turns it on\r\n");
        println!("Left off. F1, MFG UNLOCKER turns it on later.");
        return false;
    }
    let mut text = std::fs::read_to_string(menu_file).unwrap_or_default();
    if !text.is_empty() && !text.ends_with('\n') {
        text.push_str("\r\n");
    }
    text.push_str("BRAVICE_MFG_UNLOCKER=1\r\n");
    if let Err(e) = std::fs::write(menu_file, text) {
        println!("Could not save the choice ({e}); on for this start only.");
    }
    true
}

/// With MFG Unlocker on: the DLL, fetched first where it is missing (no question: turning it on
/// was the choice). `None`: not there (the reason said).
fn mfg_dll() -> Option<PathBuf> {
    let to = mfg_home().ok()?;
    let dll = to.join(MFG_DLL);
    if !dll.is_file() {
        println!("MFG UNLOCKER is on and not on this PC yet: downloading it.");
        if let Err(e) = fetch_mfg(&to) {
            println!("{e:#}");
            return None;
        }
    }
    Some(dll)
}

/// Loads MFG Unlocker (`BRAVICE_MFG_UNLOCKER_DLL`, set by [`prepare`] with the option on) into
/// this process, before the layer makes its device or loads Streamline: it wraps NVIDIA's frame
/// generation from there, as it would loaded by Windows in place of `winmm.dll`. It writes its
/// own logs and settings (`RTXMFG-...`) beside the program; Backspace opens its menu.
pub(crate) fn load_mfg() {
    let Some(dll) = std::env::var_os("BRAVICE_MFG_UNLOCKER_DLL").filter(|v| !v.is_empty()).map(PathBuf::from) else {
        return;
    };
    match bravice_hle::streamline::load_mod("MFG Unlocker (F1, MFG UNLOCKER)", &dll) {
        Ok(()) => println!("MFG Unlocker loaded ({}). Backspace opens its menu.", dll.display()),
        Err(code) => println!("MFG Unlocker did not load (Windows error {code}): running without it."),
    }
}

/// `D3D12` beside this program: where Windows looks for Microsoft's newer
/// Direct3D 12 runtime (main.rs's `D3D12SDKPath`).
fn d3d12_dir() -> Result<PathBuf> {
    let program = std::env::current_exe().context("this program's own path")?;
    Ok(program.parent().map(Path::to_path_buf).unwrap_or_default().join("D3D12"))
}

/// The highest shader model the default GPU runs, asked by a process of our
/// own (`bravice shader-model`: a process keeps the first Direct3D 12 runtime
/// it loads, and this one is yet to choose). `None`: no answer.
fn shader_model() -> Option<(u32, u32)> {
    let program = std::env::current_exe().ok()?;
    let out = std::process::Command::new(program)
        .arg("shader-model")
        .env_remove("BRAVICE_LOG_FILE")
        .stdin(std::process::Stdio::null())
        .stderr(std::process::Stdio::null())
        .output()
        .ok()?;
    let text = String::from_utf8_lossy(&out.stdout);
    let (major, minor) = text.lines().rev().find_map(|l| l.trim().split_once('.'))?;
    Some((major.parse().ok()?, minor.parse().ok()?))
}

/// Runs the fetcher: Microsoft's D3D12Core.dll from nuget.org into `to`.
fn fetch_d3d12(to: &Path) -> Result<()> {
    std::fs::create_dir_all(to).with_context(|| format!("creating {} (beside bravice.exe)", to.display()))?;
    let script = std::env::temp_dir().join(format!("bravice-get-d3d12-{}.ps1", std::process::id()));
    std::fs::write(&script, FETCH_D3D12).with_context(|| format!("writing {}", script.display()))?;
    let status = std::process::Command::new("powershell.exe")
        .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File"])
        .arg(&script)
        .arg("-To")
        .arg(to)
        .status()
        .context("starting Windows PowerShell")?;
    let _ = std::fs::remove_file(&script);
    anyhow::ensure!(
        status.success() && to.join("D3D12Core.dll").is_file(),
        "Microsoft's Direct3D 12 runtime did not arrive (see above)"
    );
    Ok(())
}

/// `bravice get-d3d12`.
pub(crate) fn get_d3d12() -> Result<()> {
    fetch_d3d12(&d3d12_dir()?)
}

/// Makes sure the GPU runs the translated shaders' model (6.6) before the
/// title starts: where Windows' own Direct3D 12 does not (Windows 10),
/// Microsoft's newer runtime is fetched beside this program, after asking.
/// Below 6.6 every pipeline is refused and the title closes within seconds,
/// so a start that still cannot run it stops here, saying why.
///
/// On Windows 10 the runtime is fetched even where its own reports 6.6 or
/// more (an up-to-date driver says 6.8): Windows 10's own Direct3D 12
/// refuses the root signatures the translated shaders need (descriptor
/// heaps indexed directly), and the title closed a second after its first
/// frame (2026-11-27, Windows 10 21H2 LTSC with an RTX 4060, issue #290;
/// #123 and discussion #186 found the same refusal).
pub(crate) fn check_shader_model() -> Result<()> {
    let needed = bravice_hle::streamline::SHADER_MODEL_NEEDED;
    let Some(found) = shader_model() else { return Ok(()) };
    let to = d3d12_dir()?;
    let had = to.join("D3D12Core.dll").is_file();
    let windows_10 = !had && crate::windows_build().is_some_and(|build| build < 22000);
    if found >= needed && !windows_10 {
        return Ok(());
    }
    if !had {
        if found < needed {
            println!("This PC's Direct3D 12 runs shader model {}.{}, and the game's translated shaders need 6.6.", found.0, found.1);
            println!("Windows 10's own Direct3D 12 stops at 6.5; Microsoft's newer runtime (the D3D12 Agility SDK)");
            println!("runs 6.6.");
        } else {
            println!("This is Windows 10: its own Direct3D 12 refuses root signatures the game's translated shaders");
            println!("need, and the game would close at the start. Microsoft's newer runtime (the D3D12 Agility SDK)");
            println!("takes them.");
        }
        println!("It is Microsoft's own, under Microsoft's licence, from nuget.org (about 22 MB, once),");
        println!("and goes into {}.", to.display());
        let yes = if std::io::stdin().is_terminal() {
            print!("Download it now? [Y/n] ");
            let _ = std::io::stdout().flush();
            let mut answer = String::new();
            let _ = std::io::stdin().read_line(&mut answer);
            !answer.trim().to_ascii_lowercase().starts_with('n')
        } else {
            true
        };
        if yes {
            match fetch_d3d12(&to) {
                Ok(()) => {
                    // This process is yet to load Direct3D 12: it asks for the file now there.
                    crate::match_d3d12_core();
                    match shader_model() {
                        Some(now) if now >= needed => {
                            println!("Shader model {}.{} with Microsoft's runtime. Starting the game.", now.0, now.1);
                            return Ok(());
                        }
                        now => {
                            let now = now.unwrap_or(found);
                            println!("With Microsoft's runtime the GPU still runs shader model {}.{}.", now.0, now.1);
                        }
                    }
                }
                Err(e) => println!("{e:#}"),
            }
        }
    }
    if found >= needed {
        println!("Starting with Windows 10's own Direct3D 12: the game may close at the start.");
        println!("`bravice get-d3d12` fetches Microsoft's newer runtime later.");
        return Ok(());
    }
    let now = shader_model().unwrap_or(found);
    anyhow::bail!(
        "this PC's Direct3D 12 runs shader model {}.{}, and the game needs 6.6: every shader would be \
         refused and the game would close at once. {}",
        now.0,
        now.1,
        if to.join("D3D12Core.dll").is_file() {
            "Microsoft's newer runtime is in place (D3D12 beside bravice.exe), so it is the graphics \
             driver: update it, or use Windows 11"
        } else {
            "`bravice get-d3d12` fetches Microsoft's newer runtime into D3D12 beside bravice.exe; \
             or use Windows 11"
        }
    )
}

/// DLLs beside this program under the names of Windows' own that it loads (a
/// mod's proxy: MFG Unlocker as `winmm.dll` unlocks DLSS Frame Generation on
/// RTX 20 and 30 cards), for the log: a report then says what else ran.
fn mod_dlls(here: &Path) -> Vec<String> {
    const NAMES: [&str; 7] = ["winmm.dll", "version.dll", "dxgi.dll", "d3d12.dll", "xinput1_4.dll", "dinput8.dll", "winhttp.dll"];
    NAMES.iter().filter(|n| here.join(n).is_file()).map(|n| (*n).to_owned()).collect()
}

/// How long the first start of a new bravice.exe plays before it restarts,
/// counted from the first frame of the game's world (100 draws or more).
const WARMUP_SECONDS: u32 = 10;

/// The file that says this bravice.exe (its bytes) had its warm-up start:
/// `%LOCALAPPDATA%\bravice\warmed\<hash>`. `None`: the exe could not be read.
fn warmup_mark(home: &Path, program: &Path) -> Option<PathBuf> {
    let bytes = std::fs::read(program).ok()?;
    let hash = blake3::hash(&bytes).to_hex();
    Some(home.join("warmed").join(&hash.as_str()[..16]))
}

/// What a start needs once its settings are in the environment.
pub(crate) struct Ready {
    pub(crate) exe: PathBuf,
    pub(crate) series_s: bool,
}

/// Finds the title, puts the settings into the environment and names the
/// log file (`BRAVICE_LOG_FILE`). Called first thing, before any thread of
/// ours is started and before logging is set up.
pub(crate) fn prepare(o: &Play) -> Result<Ready> {
    let program = std::env::current_exe().context("this program's own path")?;
    let here = program.parent().map(Path::to_path_buf).unwrap_or_default();
    let exe = match &o.exe {
        Some(exe) => exe.clone(),
        None => [here.join(GAME), PathBuf::from(GAME)].into_iter().find(|p| p.is_file()).with_context(|| {
            format!(
                "no {GAME} beside this program ({}): put the program into your own dump's folder, \
                 or name the title's executable (`bravice play <path to {GAME}>`)",
                here.display()
            )
        })?,
    };
    anyhow::ensure!(exe.is_file(), "no {}", exe.display());
    let exe = std::fs::canonicalize(&exe).unwrap_or(exe);
    // (Windows' own long form `\\?\C:\...` back to the plain one.)
    let exe = PathBuf::from(exe.to_string_lossy().trim_start_matches(r"\\?\").to_owned());

    check_shader_model()?;

    let home = home()?;
    std::fs::create_dir_all(&home).with_context(|| format!("creating {}", home.display()))?;
    let menu_file = home.join("bravice-settings.txt");
    let menu = parse_menu(&std::fs::read_to_string(&menu_file).unwrap_or_default());
    let picked = menu.iter().rev().find(|(k, _)| k == "BRAVICE_MENU_DLSS").map(|(_, v)| v.as_str());
    if picked.unwrap_or(o.dlss.as_str()) != "off" && streamline_dir(&here).is_none() {
        offer_dlss(picked.is_some_and(|d| DLSS_MODES.contains(&d)));
    }
    let streamline = streamline_dir(&here);
    let (mut s, series_s) = settings(o, &menu, streamline.as_deref());
    // Mouse and keyboard (F1, MOUSE AND KEYBOARD; ItsMK1/VIctory-MnK-patches, GPL-3.0): the
    // bindings in `bindings.ini` here, written with the defaults the first time; a
    // BRAVICE_MNK_BINDINGS already set (--set) names another file.
    if s.get("BRAVICE_MNK").is_some_and(|v| v == "1")
        && !s.contains_key("BRAVICE_MNK_BINDINGS")
        && let Some(file) = mnk_bindings()
    {
        println!("mouse/keyboard on: keys and sensitivity in {}", file.display());
        s.insert("BRAVICE_MNK_BINDINGS".to_owned(), file.to_string_lossy().into_owned());
    }
    // FSR 3 made ready: AMD's files, asked for only where they would be used (FSR 3 chosen,
    // or a card without DLSS Frame Generation).
    if s.contains_key("BRAVICE_FSR_FRAMEGEN") {
        if fidelityfx_dir(&here).is_none() {
            let chosen = s.get("BRAVICE_MENU_FG_TYPE").is_some_and(|t| t == "fsr");
            let card = bravice_hle::streamline::adapter_name().unwrap_or_default();
            if chosen || !bravice_hle::streamline::dlss_framegen_card(&card) {
                offer_fsr(if chosen { "" } else { &card });
            }
        }
        if let Some(dir) = fidelityfx_dir(&here) {
            s.insert("BRAVICE_FIDELITYFX_DIR".to_owned(), dir.to_string_lossy().into_owned());
        }
    }
    // MFG Unlocker (F1, MFG UNLOCKER): DLSS frame generation on RTX 20 and 30 cards. Asked once
    // on such a card with DLSS on, where the choice was never made and no mod DLL is beside us.
    let mods = mod_dlls(&here);
    if s.contains_key("BRAVICE_DLSS")
        && !menu.iter().any(|(k, _)| k == "BRAVICE_MFG_UNLOCKER")
        && !s.contains_key("BRAVICE_MFG_UNLOCKER")
        && mods.is_empty()
        && let Some(card) = bravice_hle::streamline::adapter_name().filter(|c| older_rtx(c))
        && offer_mfg(&card, &menu_file)
    {
        s.insert("BRAVICE_MFG_UNLOCKER".to_owned(), "1".to_owned());
    }
    if s.get("BRAVICE_MFG_UNLOCKER").is_some_and(|v| v == "1")
        && let Some(dll) = mfg_dll()
    {
        s.insert("BRAVICE_MFG_UNLOCKER_DLL".to_owned(), dll.to_string_lossy().into_owned());
    }
    // The first start of this bravice.exe (no mark for its bytes yet): the game plays a little
    // and starts again by itself (crates\bravice-gpu\src\host\menu.rs, `warmup`), since a new
    // exe's first run stays at about 14 fps. `--set BRAVICE_WARMUP_RESTART=0`: not done.
    // Only with DLSS Frame Generation ready or on: its swap chain (Streamline's) is what held
    // a first run at 14 fps (#515, #574); without it a first run plays at full speed.
    if !s.contains_key("BRAVICE_WARMUP_RESTART")
        && s.get("BRAVICE_FRAMEGEN").is_some_and(|v| v == "1")
        && let Some(mark) = warmup_mark(&home, &program)
        && !mark.exists()
    {
        println!("First start of this version of bravice.exe: the game restarts by itself {WARMUP_SECONDS} seconds after it");
        println!("loads into the game (press A at the title screen), once (a new version's first run otherwise stays at about 14 fps).");
        s.insert("BRAVICE_WARMUP_RESTART".to_owned(), WARMUP_SECONDS.to_string());
        s.insert("BRAVICE_WARMUP_MARK".to_owned(), mark.to_string_lossy().into_owned());
    }
    // Where the menu saves, and how it starts the title again: with this start's options.
    s.insert("BRAVICE_MENU_FILE".to_owned(), menu_file.to_string_lossy().into_owned());
    s.insert("BRAVICE_MENU_PLAY".to_owned(), program.to_string_lossy().into_owned());
    s.insert("BRAVICE_MENU_ARGS".to_owned(), restart_args(o, &exe));
    let log = log_file(&home.join("logs"))?;
    let console = if series_s { "series-s" } else { "series-x" };
    let line: Vec<String> = s.iter().map(|(k, v)| format!("{k}={v}")).collect();
    let mods_line = if mods.is_empty() {
        String::new()
    } else {
        println!("Beside this program, loaded in its place by Windows: {} (a mod, e.g. MFG Unlocker).", mods.join(", "));
        format!("# beside bravice.exe (mods, loaded instead of Windows' own): {}\n", mods.join(" "))
    };
    std::fs::write(&log, format!("# console={console} build=release switches: {}\n{mods_line}", line.join(" ")))
        .with_context(|| format!("writing {}", log.display()))?;
    println!("Log: {}", log.display());
    s.insert("BRAVICE_LOG_FILE".to_owned(), log.to_string_lossy().into_owned());

    let leftover: Vec<String> = std::env::vars_os()
        .filter_map(|(k, _)| k.into_string().ok())
        .filter(|k| k.starts_with("BRAVICE_") && !KEPT.contains(&k.as_str()))
        .collect();
    // SAFETY: the first thing this process does: no other thread of ours runs yet.
    unsafe {
        for k in leftover {
            std::env::remove_var(k);
        }
        for (k, v) in &s {
            std::env::set_var(k, v);
        }
    }
    Ok(Ready { exe, series_s })
}

/// A PowerShell word holding `text` as it is.
fn quoted(text: &str) -> String {
    format!("'{}'", text.replace('\'', "''"))
}

/// The arguments the warm-up and the F1 menu's restarts start the title
/// again with (`BRAVICE_MENU_ARGS`, after `& '<bravice.exe>'` in PowerShell):
/// this start's own options, so those given on the command line (`--series-s`,
/// `--dlss`, `--framegen`, `--set` ...) are kept. Values saved in the F1 menu
/// still win over them, as at every start. A preload is not asked again.
fn restart_args(o: &Play, exe: &Path) -> String {
    let mut args = vec!["play".to_owned(), quoted(&exe.to_string_lossy())];
    if o.series_s {
        args.push("--series-s".to_owned());
    }
    args.extend(["--res".to_owned(), quoted(&o.res), "--dlss".to_owned(), quoted(&o.dlss)]);
    if let Some(x) = o.framegen {
        args.extend(["--framegen".to_owned(), x.to_string()]);
    }
    if o.framegen_ready && !o.no_framegen_ready {
        args.push("--framegen-ready".to_owned());
    }
    args.extend(["--fg-type".to_owned(), quoted(&o.fg_type), "--fps".to_owned(), o.fps.to_string()]);
    for more in &o.more {
        args.extend(["--set".to_owned(), quoted(more)]);
    }
    args.join(" ")
}

/// After a start that went wrong in a window of its own (a double click):
/// the text stays until a key is pressed.
pub(crate) fn hold_window() {
    if std::io::stdin().is_terminal() {
        print!("Press Enter to close this window.");
        let _ = std::io::stdout().flush();
        let _ = std::io::stdin().read_line(&mut String::new());
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Mouse and keyboard get their bindings file whenever they are asked for and none is
    /// named (the launcher's `bravice run` included), and an explicit one is kept.
    #[test]
    fn mouse_and_keyboard_get_their_bindings() {
        use std::ffi::OsStr;
        assert!(wants_mnk_bindings(Some(OsStr::new("1")), None));
        assert!(wants_mnk_bindings(Some(OsStr::new("1")), Some(OsStr::new(""))));
        assert!(!wants_mnk_bindings(Some(OsStr::new("1")), Some(OsStr::new("D:\\mine.ini"))));
        assert!(!wants_mnk_bindings(None, None));
        assert!(!wants_mnk_bindings(Some(OsStr::new("0")), None));
        // The defaults written the first time read as bindings.
        assert!(MNK_BINDINGS.contains("Sensitivity") && MNK_BINDINGS.contains("RT = Mouse1"));
    }

    fn options() -> Play {
        Play {
            exe: None,
            series_s: false,
            res: "1440".to_owned(),
            dlss: "quality".to_owned(),
            framegen: None,
            framegen_ready: false,
            no_framegen_ready: false,
            fg_type: "auto".to_owned(),
            fps: 1000,
            more: Vec::new(),
            preload: false,
        }
    }

    #[test]
    fn a_restart_keeps_the_options_of_the_command_line() {
        use clap::Parser;
        #[derive(clap::Parser)]
        struct Line {
            #[command(flatten)]
            play: Play,
        }
        let exe = Path::new(r"C:\Games\GTA VI's\game_scarlett_master.exe");
        let first = [
            "x", "--series-s", "--dlss", "performance", "--framegen", "2", "--fg-type", "dlss", "--set", "BRAVICE_MFG_UNLOCKER=1", "--set",
            "BRAVICE_X=a b", "--preload",
        ];
        let o = Line::try_parse_from(first).unwrap().play;
        let args = restart_args(&o, exe);
        assert_eq!(
            args,
            r"play 'C:\Games\GTA VI''s\game_scarlett_master.exe' --series-s --res '1440' --dlss 'performance' --framegen 2 --fg-type 'dlss' --fps 1000 --set 'BRAVICE_MFG_UNLOCKER=1' --set 'BRAVICE_X=a b'"
        );
        // Read back as PowerShell reads it: the same options again, and no preload.
        let mut words: Vec<String> = Vec::new();
        let (mut word, mut open, mut chars) = (String::new(), false, args.chars().peekable());
        while let Some(c) = chars.next() {
            match c {
                '\'' if open && chars.peek() == Some(&'\'') => {
                    word.push('\'');
                    chars.next();
                }
                '\'' => open = !open,
                ' ' if !open => words.push(std::mem::take(&mut word)),
                _ => word.push(c),
            }
        }
        words.push(word);
        assert_eq!(words[1], exe.to_string_lossy());
        let again = Line::try_parse_from(std::iter::once("x".to_owned()).chain(words.into_iter().skip(2))).unwrap().play;
        assert_eq!(restart_args(&again, exe), args);
        assert!(o.preload && !again.preload);
        let plain = Line::try_parse_from(["x"]).unwrap().play;
        assert_eq!(
            restart_args(&plain, exe),
            r"play 'C:\Games\GTA VI''s\game_scarlett_master.exe' --res '1440' --dlss 'quality' --fg-type 'auto' --fps 1000"
        );
    }

    #[test]
    fn saved_texture_settings_cannot_restore_the_cutscene_backlog() {
        let menu = vec![
            ("BRAVICE_MENU_CONSOLE".to_owned(), "series-s".to_owned()),
            ("BRAVICE_LEVELS_ON_DEMAND".to_owned(), "auto".to_owned()),
            ("BRAVICE_TEXTURE_ROOM_PERCENT".to_owned(), "82".to_owned()),
            ("BRAVICE_TEXTURE_CATCHUP".to_owned(), "0".to_owned()),
            ("BRAVICE_CARD_ROOM_FOR_TARGETS_MB".to_owned(), "3072".to_owned()),
            ("BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS".to_owned(), "20000".to_owned()),
            ("BRAVICE_LATE_WAIT".to_owned(), "2".to_owned()),
            ("BRAVICE_SUBMIT_FRAMES".to_owned(), "1".to_owned()),
            ("BRAVICE_CARD_BUFFER_BUDGET_PERCENT".to_owned(), "97".to_owned()),
            ("BRAVICE_STREAMLINE_PRESENT".to_owned(), "0".to_owned()),
            ("BRAVICE_OFF_LINE".to_owned(), "0".to_owned()),
            ("BRAVICE_INPLACE".to_owned(), "2".to_owned()),
            ("BRAVICE_LOOK_MEMO".to_owned(), "0".to_owned()),
            ("BRAVICE_SUBMIT_SPLIT".to_owned(), "0".to_owned()),
        ];
        let (s, _) = settings(&options(), &menu, Some(Path::new(r"C:\nvidia")));
        let get = |k: &str| s.get(k).map(String::as_str);
        assert_eq!(get("BRAVICE_LEVELS_ON_DEMAND"), Some("0"));
        assert_eq!(get("BRAVICE_TEXTURE_ROOM_PERCENT"), Some("86"));
        assert_eq!(get("BRAVICE_TEXTURE_CATCHUP"), Some("1"));
        assert_eq!(get("BRAVICE_LOOK_MEMO"), Some("1"));
        assert_eq!(get("BRAVICE_SUBMIT_SPLIT"), Some("1"));
        assert_eq!(get("BRAVICE_CARD_ROOM_FOR_TARGETS_MB"), Some("1536"));
        assert_eq!(get("BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS"), Some("8000"));
        assert_eq!(get("BRAVICE_LATE_WAIT"), Some("3"));
        assert_eq!(get("BRAVICE_SUBMIT_FRAMES"), Some("2"));
        assert_eq!(get("BRAVICE_CARD_BUFFER_BUDGET_PERCENT"), Some("90"));
        assert_eq!(get("BRAVICE_STREAMLINE_PRESENT"), Some("1"));
        assert_eq!(get("BRAVICE_INDEX_HEAP_SPANS"), Some("1"));
        assert_eq!(get("BRAVICE_QUICK_FIND_WINDOWS"), Some("1"));
        assert_eq!(get("BRAVICE_AMBIENT"), Some("1.0"));
        assert_eq!(get("BRAVICE_AMBIENT_SHADE"), Some("0.6"));
        assert_eq!(get("BRAVICE_KEEP_SHOWN"), Some("2"));
        assert_eq!(get("BRAVICE_OFF_LINE"), Some("1"));
        assert_eq!(get("BRAVICE_INPLACE"), None);
    }

    #[test]
    fn performance_invariants_override_f1_and_launcher_set_values() {
        let mut o = options();
        o.more = vec![
            "BRAVICE_LOOK_MEMO=0".to_owned(),
            "BRAVICE_NEW_BATCH=0".to_owned(),
            "BRAVICE_SUBMIT_SPLIT=0".to_owned(),
        ];
        let menu = parse_menu("BRAVICE_LOOK_MEMO=0\nBRAVICE_SUBMIT_SPLIT=0\n");
        let (s, _) = settings(&o, &menu, Some(Path::new(r"C:\\nvidia")));
        assert_eq!(s.get("BRAVICE_LOOK_MEMO").map(String::as_str), Some("1"));
        assert_eq!(s.get("BRAVICE_NEW_BATCH").map(String::as_str), Some("1"));
        assert_eq!(s.get("BRAVICE_SUBMIT_SPLIT").map(String::as_str), Some("1"));
    }

    #[test]
    fn six_core_hosts_keep_list_workers_off_but_overlap_submissions() {
        assert_eq!(thin_translation_default(6), "0");
        assert_eq!(thin_translation_default(12), "0");
        assert_eq!(thin_translation_default(16), "1");

        let (s, _) = settings(&options(), &[], Some(Path::new(r"C:\nvidia")));
        let get = |k: &str| s.get(k).map(String::as_str);
        assert_eq!(get("BRAVICE_SUBMIT_FRAMES"), Some("2"));
        assert_eq!(get("BRAVICE_LATE_WAIT"), Some("3"));
        assert_eq!(get("BRAVICE_TEXTURE_CATCHUP"), Some("1"));
    }

    #[test]
    fn a_plain_start_is_the_launchers() {
        let dir = Path::new(r"C:\nvidia");
        let (s, series_s) = settings(&options(), &[], Some(dir));
        assert!(!series_s);
        for (k, v) in SETTINGS {
            assert_eq!(s.get(*k).map(String::as_str), Some(*v), "{k}");
        }
        let get = |k: &str| s.get(k).map(String::as_str);
        assert_eq!(get("BRAVICE_NATIVE_1440P"), Some("1"));
        assert_eq!((get("BRAVICE_DLSS"), get("BRAVICE_DLSS_MODE")), (Some("1"), Some("quality")));
        assert_eq!(get("BRAVICE_STREAMLINE_DIR"), Some(r"C:\nvidia"));
        // DLSS-only uses Streamline's present proxy and leaves 14% for the upscaler
        // and transient targets. No frame-generation swap chain is created.
        assert!(!s.contains_key("BRAVICE_FRAMEGEN") && !s.contains_key("BRAVICE_FRAMEGEN_X"));
        assert!(!s.contains_key("BRAVICE_FSR_FRAMEGEN"));
        assert_eq!(get("BRAVICE_TEXTURE_ROOM_PERCENT"), Some("86"));
        assert_eq!(get("BRAVICE_LEVELS_ON_DEMAND"), Some("0"));
        assert_eq!(get("BRAVICE_STREAMLINE_PRESENT"), Some("1"));
        assert_eq!(get("BRAVICE_OFF_LINE"), Some("1"));
        // ready, off, with a little memory held back for it, when asked
        let mut o = options();
        o.framegen_ready = true;
        let (s, _) = settings(&o, &[], Some(dir));
        let get = |k: &str| s.get(k).map(String::as_str);
        assert_eq!((get("BRAVICE_FRAMEGEN"), get("BRAVICE_FRAMEGEN_X")), (Some("1"), Some("0")));
        assert_eq!(get("BRAVICE_TEXTURE_ROOM_PERCENT"), Some("86"));
        assert_eq!(get("BRAVICE_FRAME_INTERVAL_US"), Some("1000"));
        assert_eq!((get("BRAVICE_MENU_DLSS"), get("BRAVICE_MENU_FRAMEGEN")), (Some("quality"), Some("0")));
        assert_eq!((get("BRAVICE_MENU_CONSOLE"), get("BRAVICE_MENU_FPS")), (Some("series-x"), Some("1000")));
    }

    #[test]
    fn without_nvidias_files_there_is_no_dlss() {
        let (s, _) = settings(&options(), &[], None);
        let get = |k: &str| s.get(k).map(String::as_str);
        assert!(!s.contains_key("BRAVICE_DLSS") && !s.contains_key("BRAVICE_FRAMEGEN"));
        assert_eq!(get("BRAVICE_MENU_DLSS"), Some("off"));
        // nor FSR 3 frame generation, off and not made ready
        assert!(!s.contains_key("BRAVICE_FSR_FRAMEGEN") && !s.contains_key("BRAVICE_FRAMEGEN_X"));
        assert!(!s.contains_key("BRAVICE_TEXTURE_ROOM_PERCENT"));
        assert_eq!(get("BRAVICE_MENU_FG_TYPE"), Some("auto"));
        // nor when asked: made ready without DLSS, the title's own FidelityFX check stopped the
        // game (#331, #459)
        let mut o = options();
        o.framegen_ready = true;
        let (s, _) = settings(&o, &[], None);
        assert!(!s.contains_key("BRAVICE_FSR_FRAMEGEN") && !s.contains_key("BRAVICE_FRAMEGEN_X"));
    }

    #[test]
    fn fsr_chosen_leaves_dlss_frame_generation_unasked() {
        let mut o = options();
        o.framegen = Some(3);
        let menu = parse_menu("BRAVICE_MENU_FG_TYPE=fsr\r\n");
        let (s, _) = settings(&o, &menu, Some(Path::new("x")));
        let get = |k: &str| s.get(k).map(String::as_str);
        assert_eq!((get("BRAVICE_DLSS"), get("BRAVICE_FRAMEGEN")), (Some("1"), None));
        assert_eq!((get("BRAVICE_FSR_FRAMEGEN"), get("BRAVICE_FRAMEGEN_X")), (Some("1"), Some("3")));
        assert_eq!((get("BRAVICE_MENU_FG_TYPE"), get("BRAVICE_MENU_FRAMEGEN")), (Some("fsr"), Some("3")));
        // dlss: no FSR 3
        o.fg_type = "dlss".to_owned();
        let (s, _) = settings(&o, &[], Some(Path::new("x")));
        assert_eq!((s.get("BRAVICE_FRAMEGEN").map(String::as_str), s.get("BRAVICE_FSR_FRAMEGEN")), (Some("1"), None));
    }

    #[test]
    fn what_the_menu_saved_goes_over_the_options() {
        let menu = parse_menu(
            "# Saved by the F1 menu\r\nBRAVICE_MENU_FRAMEGEN=6\r\nBRAVICE_MENU_CONSOLE=series-s\r\n\
             BRAVICE_MENU_DLSS=performance\r\nBRAVICE_MENU_FPS=60\r\nBRAVICE_BVH_BUILDER=\r\n\
             BRAVICE_AMBIENT=0.5\r\nBRAVICE_EARLY_DEPTH=\r\nnot a setting=1\r\n",
        );
        let (s, series_s) = settings(&options(), &menu, Some(Path::new("x")));
        let get = |k: &str| s.get(k).map(String::as_str);
        assert!(series_s);
        // the Series S profile has no picture size of its own
        assert_eq!(get("BRAVICE_NATIVE_1440P"), None);
        assert_eq!((get("BRAVICE_DLSS_MODE"), get("BRAVICE_FRAMEGEN_X")), (Some("performance"), Some("6")));
        assert_eq!(get("BRAVICE_TEXTURE_ROOM_PERCENT"), Some("80"));
        assert_eq!(get("BRAVICE_FRAME_INTERVAL_US"), Some("16667"));
        // a switch with a value is set, an empty one unset; the menu's own choices are not switches
        assert_eq!((get("BRAVICE_AMBIENT"), get("BRAVICE_EARLY_DEPTH")), (Some("0.5"), None));
        assert_eq!(get("BRAVICE_BVH_BUILDER"), None);
        assert_eq!(get("BRAVICE_MENU_FRAMEGEN"), Some("6"));
        // Series S uses a smaller target reserve than Series X and releases it after settling.
        assert_eq!(get("BRAVICE_CARD_ROOM_FOR_TARGETS_MB"), Some("1536"));
        assert_eq!(get("BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS"), Some("8000"));
    }

    #[test]
    fn the_series_s_picture_sets_the_scene() {
        let get = |s: &BTreeMap<String, String>, k: &str| s.get(k).cloned();
        let s_menu = |more: &str| parse_menu(&format!("BRAVICE_MENU_CONSOLE=series-s\r\n{more}"));
        // not saved yet: the DLSS mode's size, and the mode as it was
        let (s, _) = settings(&options(), &s_menu("BRAVICE_MENU_DLSS=balanced\r\n"), Some(Path::new("x")));
        assert_eq!(get(&s, "BRAVICE_MENU_S_RES").as_deref(), Some("626"));
        assert_eq!(get(&s, "BRAVICE_DLSS_MODE").as_deref(), Some("balanced"));
        // 540 with DLSS: its performance mode, whatever the DLSS line held
        let (s, _) = settings(&options(), &s_menu("BRAVICE_MENU_DLSS=quality\r\nBRAVICE_MENU_S_RES=540\r\n"), Some(Path::new("x")));
        assert_eq!(get(&s, "BRAVICE_DLSS_MODE").as_deref(), Some("performance"));
        assert_eq!(get(&s, "BRAVICE_MENU_DLSS").as_deref(), Some("performance"));
        assert_eq!(get(&s, "BRAVICE_FSR_PATH"), None);
        // DLAA is 1080
        let (s, _) = settings(&options(), &s_menu("BRAVICE_MENU_DLSS=dlaa\r\n"), Some(Path::new("x")));
        assert_eq!((get(&s, "BRAVICE_DLSS_MODE").as_deref(), get(&s, "BRAVICE_MENU_S_RES").as_deref()), (Some("dlaa"), Some("1080")));
        // without DLSS (off, or no NVIDIA files): the game's 720, never the title's FidelityFX path
        for (more, dir) in [("BRAVICE_MENU_DLSS=off\r\nBRAVICE_MENU_S_RES=540\r\n", Some(Path::new("x"))), ("BRAVICE_MENU_S_RES=540\r\n", None)] {
            let (s, _) = settings(&options(), &s_menu(more), dir);
            assert_eq!((get(&s, "BRAVICE_DLSS"), get(&s, "BRAVICE_FSR_PATH"), get(&s, "BRAVICE_DLSS_MODE")), (None, None, None));
            assert_eq!(get(&s, "BRAVICE_MENU_S_RES").as_deref(), Some("720"));
        }
        // 720 without DLSS: the game as it is
        let (s, _) = settings(&options(), &s_menu("BRAVICE_MENU_DLSS=off\r\nBRAVICE_MENU_S_RES=720\r\n"), None);
        assert_eq!((get(&s, "BRAVICE_FSR_PATH"), get(&s, "BRAVICE_DLSS_MODE")), (None, None));
        // Series X: the Series S size changes nothing
        let (s, series_s) = settings(&options(), &parse_menu("BRAVICE_MENU_S_RES=540\r\n"), Some(Path::new("x")));
        assert!(!series_s);
        assert_eq!((get(&s, "BRAVICE_DLSS_MODE").as_deref(), get(&s, "BRAVICE_FSR_PATH")), (Some("quality"), None));
    }

    #[test]
    fn options_and_set_are_applied() {
        let mut o = options();
        (o.res, o.dlss, o.framegen, o.fps) = ("1080to1440".to_owned(), "off".to_owned(), Some(4), 30);
        o.more = vec!["BRAVICE_AMBIENT=0".to_owned(), "BRAVICE_NEW = 2".to_owned()];
        let (s, _) = settings(&o, &[], Some(Path::new("x")));
        let get = |k: &str| s.get(k).map(String::as_str);
        assert_eq!((get("BRAVICE_RENDER_1080P"), get("BRAVICE_NATIVE_1440P")), (Some("1"), None));
        // no DLSS, so no frame generation either
        assert_eq!((get("BRAVICE_DLSS"), get("BRAVICE_FRAMEGEN")), (None, None));
        assert_eq!(get("BRAVICE_FRAME_INTERVAL_US"), Some("33333"));
        assert_eq!((get("BRAVICE_AMBIENT"), get("BRAVICE_NEW")), (Some("0"), Some("2")));
    }

    /// AMD's files are offered only to cards without DLSS Frame Generation (or FSR 3 chosen).
    #[test]
    fn cards_with_dlss_frame_generation() {
        use bravice_hle::streamline::dlss_framegen_card as fg;
        assert!(fg("NVIDIA GeForce RTX 5070") && fg("NVIDIA GeForce RTX 4070 SUPER") && fg("NVIDIA GeForce RTX 5090 Laptop GPU"));
        assert!(!fg("NVIDIA GeForce RTX 3080 Ti") && !fg("NVIDIA GeForce RTX 2060") && !fg("NVIDIA GeForce GTX 1080"));
        assert!(!fg("AMD Radeon RX 7900 XTX") && !fg("Intel(R) Arc(TM) A770 Graphics") && !fg(""));
        // Workstation cards (#312): Ada and Blackwell have it, Turing and Ampere not.
        assert!(fg("NVIDIA RTX PRO 4000 Blackwell SFF Edition") && fg("NVIDIA RTX 2000 Ada Generation") && fg("NVIDIA RTX 6000 Ada Generation"));
        assert!(!fg("Quadro RTX 5000") && !fg("NVIDIA Quadro RTX 4000") && !fg("NVIDIA RTX A4500") && !fg("NVIDIA RTX A2000 12GB"));
    }

    /// MFG Unlocker is offered only to RTX 20 and 30 cards.
    #[test]
    fn cards_offered_mfg_unlocker() {
        assert!(older_rtx("NVIDIA GeForce RTX 3080 Ti") && older_rtx("NVIDIA GeForce RTX 2060 SUPER") && older_rtx("NVIDIA GeForce RTX 3050 Laptop GPU"));
        assert!(!older_rtx("NVIDIA GeForce RTX 5070") && !older_rtx("NVIDIA GeForce RTX 4090") && !older_rtx("NVIDIA GeForce GTX 1080"));
        assert!(!older_rtx("NVIDIA RTX A2000") && !older_rtx("AMD Radeon RX 7900 XTX") && !older_rtx(""));
    }

    /// Settings read again after `prepare` clears the others survive it.
    #[test]
    fn paths_and_the_named_card_are_kept() {
        for k in ["BRAVICE_HOME", "BRAVICE_ADAPTER", "BRAVICE_CACHE_DIR", "BRAVICE_DATA_DIR"] {
            assert!(KEPT.contains(&k), "{k}");
        }
    }

    #[test]
    fn stamps_are_dates() {
        assert_eq!(stamp(0), "19700101-000000");
        assert_eq!(stamp(1_795_753_200), "20261127-042000");
        assert_eq!(stamp(951_782_400), "20000229-000000");
    }
}
