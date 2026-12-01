//! `bravice warm`: host pipelines made ahead of a run (`known_pipelines`), in
//! processes of their own: a compiler that crashes or hangs costs one pipeline.

use std::collections::HashSet;
use std::io::{BufRead, BufReader, Read, Write};
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};
use std::time::{Duration, Instant};

use anyhow::{Context, Result};
use bravice_hle::known_pipelines as known;

/// Pipelines a process makes before another takes its place: the compiler's
/// and the translations' memory goes with it.
const AT_ONCE: usize = 40;
/// A pipeline that takes longer is taken for one the compiler hangs on.
const LONGEST: Duration = Duration::from_secs(180);

/// As the runs count one that takes long.
const SLOW_MS: f64 = 1000.0;

fn folder() -> Result<PathBuf> {
    let cfg = bravice_core::Config::load()?;
    Ok(cfg.cache_subdir("shaders")?.with_file_name("pipelines"))
}

pub fn run(jobs: Option<usize>, limit: Option<usize>, again: bool, used: bool, these: Option<String>) -> Result<()> {
    let dir = folder()?;
    if let Some(these) = these {
        return make(&dir, &these);
    }
    let began = Instant::now();
    // (A first preload on a PC no run has written pipelines down on yet: none known.)
    std::fs::create_dir_all(&dir).with_context(|| format!("creating {}", dir.display()))?;
    // Reuse the content-addressed host pipeline library before creating PSOs.
    // The library keys actual translated DXIL, root signature and graphics state,
    // so an unchanged pipeline can be reused even when its global translator hash changes.
    known::use_library(dir.with_file_name("shaders"));
    // Each completion marker is tied to the translated output of this
    // pipeline, not the translator's global build hash. A changed translator
    // therefore invalidates only pipelines whose effective host description
    // changed. The card and its driver's version scope the driver's own cache
    // of made pipelines; where the runtime's executable lies does not (it was
    // part of the key until 2026-11-30: a copy of the port in another folder
    // made all ~94,000 pipelines again).
    let program = std::env::current_exe().map(|p| p.to_string_lossy().to_lowercase()).unwrap_or_default();
    let (card, driver) = bravice_shader::emit::host::hardware_adapter()
        .map(|(adapter, name, _)| (name, known::driver_version(&adapter)))
        .unwrap_or_default();
    let keys = known::keys(&dir);
    let shader_fingerprints = known::fingerprints(&dir);
    if shader_fingerprints.len() != keys.len() {
        anyhow::bail!("pipeline fingerprint count does not match known pipeline count");
    }
    let fingerprints: Vec<String> =
        shader_fingerprints.iter().map(|per_pipeline| done_fingerprint(per_pipeline, &card, driver)).collect();
    let done_file = dir.join("warm-done.txt");
    let bad_file = dir.join("warm-bad.txt");
    let listed = std::fs::read_to_string(&done_file).unwrap_or_default();
    let mut done: HashSet<String> = listed.lines().filter(|line| line.split_once(' ').is_some()).map(str::to_owned).collect();

    // Records keyed by the executable's path (until this change): taken over
    // when one of the paths a run of the port was started from gives the same
    // record, so pipelines already made are not made again. Those records do
    // not name the driver: today's is taken.
    let mut by_key: std::collections::HashMap<&str, HashSet<&str>> = std::collections::HashMap::new();
    for (fingerprint, key) in listed.lines().filter_map(|line| line.split_once(' ')) {
        by_key.entry(key).or_default().insert(fingerprint);
    }
    let programs = earlier_programs(&program);
    let mut taken_over = Vec::new();
    for (n, key) in keys.iter().enumerate() {
        let Some(old) = by_key.get(key.as_str()) else { continue };
        let marker = format!("{} {key}", fingerprints[n]);
        if done.contains(&marker) {
            continue;
        }
        let found = programs.iter().any(|p| {
            let mut h = blake3::Hasher::new();
            h.update(shader_fingerprints[n].as_bytes());
            h.update(p.as_bytes());
            h.update(card.as_bytes());
            old.contains(h.finalize().to_hex().as_str())
        });
        if found {
            done.insert(marker.clone());
            taken_over.push(marker);
        }
    }
    if !taken_over.is_empty() {
        let mut file = std::fs::OpenOptions::new().create(true).append(true).open(&done_file)?;
        for marker in &taken_over {
            writeln!(file, "{marker}")?;
        }
        println!(
            "reused {} pipelines made before by the port in other folders ({} folders looked at); only changed or missing pipelines are made",
            taken_over.len(),
            programs.len()
        );
    }

    // Previous versions stored one global fingerprint for all completed
    // pipelines. Re-map those records to today's per-pipeline fingerprints
    // only when the old executable + adapter + translator identity matches.
    // This preserves a valid warm cache without trusting records from another
    // runtime, GPU or translator build.
    let mut legacy = blake3::Hasher::new();
    legacy.update(known::fingerprint().as_bytes());
    legacy.update(program.as_bytes());
    legacy.update(card.as_bytes());
    let legacy_fingerprint = legacy.finalize().to_hex()[..16].to_owned();
    let legacy_done: HashSet<&str> = listed
        .lines()
        .filter_map(|line| line.split_once(' '))
        .filter_map(|(fingerprint, key)| (fingerprint == legacy_fingerprint).then_some(key))
        .collect();
    let mut migrated = Vec::new();
    for (n, key) in keys.iter().enumerate() {
        if legacy_done.contains(key.as_str()) {
            let marker = format!("{} {key}", fingerprints[n]);
            if done.insert(marker.clone()) {
                migrated.push(marker);
            }
        }
    }
    if !migrated.is_empty() {
        let mut file = std::fs::OpenOptions::new().create(true).append(true).open(&done_file)?;
        for marker in &migrated {
            writeln!(file, "{marker}")?;
        }
        println!(
            "reused {} completed pipelines from the previous cache format; only changed or missing pipelines will be warmed",
            migrated.len()
        );
    }
    let bad = std::fs::read_to_string(&bad_file).unwrap_or_default();
    let bad: HashSet<&str> = bad.lines().filter_map(|l| l.split(' ').next()).collect();
    let early = std::fs::read_to_string(dir.join("early-pipelines.txt")).unwrap_or_default();
    let early: HashSet<&str> = early.lines().collect();
    // Those earlier runs drew with first, the others in no order (by key).
    let mut all: Vec<usize> = (0..keys.len())
        .filter(|&n| {
            let key = keys[n].as_str();
            (again || !done.contains(&format!("{} {key}", fingerprints[n]))) && !bad.contains(key) && (!used || early.contains(key))
        })
        .collect();
    all.sort_by_key(|&n| (!early.contains(keys[n].as_str()), &keys[n]));
    all.truncate(limit.unwrap_or(usize::MAX));
    let cores = std::thread::available_parallelism().map_or(4, |n| n.get());
    let jobs = jobs.unwrap_or(cores * 2 / 3).max(1);
    println!(
        "{} pipelines known, {} made before (per-pipeline translated fingerprints, on {card}), {} bad; {} to make, {jobs} processes",
        keys.len(),
        keys.iter().enumerate().filter(|(n, key)| done.contains(&format!("{} {key}", fingerprints[*n]))).count(),
        bad.len(),
        all.len()
    );
    progress(0, all.len(), false);
    let chunks: Vec<&[usize]> = all.chunks(AT_ONCE).collect();
    let next = AtomicUsize::new(0);
    let state = Mutex::new((Vec::<f64>::new(), 0usize, 0usize));
    let done_out = Mutex::new(std::fs::OpenOptions::new().create(true).append(true).open(&done_file)?);
    // (Read back by the runs: these are made beside the others, not before.)
    let slow_out = Mutex::new(std::fs::OpenOptions::new().create(true).append(true).open(dir.join("slow-pipelines.txt"))?);
    let bad_out = Mutex::new(std::fs::OpenOptions::new().create(true).append(true).open(&bad_file)?);
    std::thread::scope(|s| {
        for _ in 0..jobs.min(chunks.len()) {
            s.spawn(|| {
                while let Some(&chunk) = chunks.get(next.fetch_add(1, Ordering::Relaxed)) {
                    let mut rest = chunk;
                    while !rest.is_empty() {
                        let (made, ended) = child(rest, |n, ms, there| {
                            if ms >= SLOW_MS {
                                let _ = writeln!(lock(&slow_out), "\n{} {ms:.0}", keys[n]);
                            }
                            let mut state = lock(&state);
                            state.0.push(ms);
                            state.1 += usize::from(!there);
                            let count = state.0.len();
                            if count.is_multiple_of(1000) {
                                println!("{count} of {}, {:.0} s", all.len(), began.elapsed().as_secs_f64());
                            }
                            if count.is_multiple_of(25) {
                                progress(count, all.len(), false);
                            }
                            drop(state);
                            // One with no host pipeline was left out (a
                            // pipeline the run's switches leave out, such as
                            // `CS_RaytracingResolve` without the structure
                            // builder) or refused: not done, so that a warm
                            // with other switches still makes it.
                            if there {
                                let _ = writeln!(lock(&done_out), "{} {}", fingerprints[n], keys[n]);
                            }
                        });
                        rest = &rest[made.min(rest.len())..];
                        match (ended, rest.split_first()) {
                            (Some(why), Some((&n, after))) => {
                                // The one it was at.
                                println!("pipeline {n} {}: {why}", keys[n]);
                                let _ = writeln!(lock(&bad_out), "{} {why}", keys[n]);
                                lock(&state).2 += 1;
                                rest = after;
                            }
                            _ => break,
                        }
                    }
                }
            });
        }
    });
    let (mut times, refused, crashed) = state.into_inner().unwrap_or_else(|e| e.into_inner());
    progress(times.len(), times.len().max(1), true);
    times.sort_by(f64::total_cmp);
    let at = |q: f64| times.get((times.len() as f64 * q) as usize).copied().unwrap_or(0.0);
    println!(
        "{} made in {:.0} s ({refused} have no host pipeline, {crashed} ended their process); ms each: median {:.1}, p90 {:.1}, p99 {:.1}, most {:.0}, sum {:.0} s",
        times.len(),
        began.elapsed().as_secs_f64(),
        at(0.5),
        at(0.9),
        at(0.99),
        times.last().copied().unwrap_or(0.0),
        times.iter().sum::<f64>() / 1e3
    );
    Ok(())
}

/// `bravice preload`'s last step: the pipelines a run makes while it loads
/// (the early list) and those that take a second or more, made again in this
/// process and stored in the host pipeline library the runs load at their
/// start. `run` made them in processes of their own first, so the driver has
/// them and they come quickly; those that ended a process are left out. Not
/// all the known ones: one process holding the compiler's memory for 88,000
/// pipelines is what `AT_ONCE` keeps `run` from.
pub fn into_library(jobs: Option<usize>) -> Result<()> {
    let dir = folder()?;
    let cfg = bravice_core::Config::load()?;
    known::use_library(cfg.cache_subdir("shaders")?);
    let keys = known::keys(&dir);
    let read = |file: &str| std::fs::read_to_string(dir.join(file)).unwrap_or_default();
    let (bad, early, slow) = (read("warm-bad.txt"), read("early-pipelines.txt"), read("slow-pipelines.txt"));
    let bad: HashSet<&str> = bad.lines().filter_map(|l| l.split(' ').next()).collect();
    let early: HashSet<&str> = early.lines().collect();
    let slow: HashSet<&str> = slow.lines().filter_map(|l| l.split(' ').next()).filter(|k| !k.is_empty()).collect();
    let mut all: Vec<usize> = (0..keys.len())
        .filter(|&n| {
            let key = keys[n].as_str();
            !bad.contains(key) && (early.contains(key) || slow.contains(key))
        })
        .collect();
    all.sort_by_key(|&n| (!early.contains(keys[n].as_str()), &keys[n]));
    let threads = jobs.unwrap_or_else(|| std::thread::available_parallelism().map_or(4, |n| n.get()) * 2 / 3).max(1);
    println!("into the pipeline library: {} pipelines (loading and slow ones), {threads} threads", all.len());
    let began = Instant::now();
    let (count, made) = (AtomicUsize::new(0), AtomicUsize::new(0));
    std::thread::scope(|s| {
        for t in 0..threads {
            let these: Vec<usize> = all.iter().copied().skip(t).step_by(threads).collect();
            let (count, made, total, dir) = (&count, &made, all.len(), &dir);
            s.spawn(move || {
                known::make(dir, &these, |_, came| {
                    let Some((_, there)) = came else { return };
                    made.fetch_add(usize::from(there), Ordering::Relaxed);
                    let n = count.fetch_add(1, Ordering::Relaxed) + 1;
                    if n.is_multiple_of(500) {
                        println!("{n} of {total} in the library, {:.0} s", began.elapsed().as_secs_f64());
                    }
                });
            });
        }
    });
    known::keep_library();
    println!(
        "{} of {} in the pipeline library in {:.0} s",
        made.load(Ordering::Relaxed),
        all.len(),
        began.elapsed().as_secs_f64()
    );
    Ok(())
}

fn lock<T>(m: &Mutex<T>) -> std::sync::MutexGuard<'_, T> {
    m.lock().unwrap_or_else(|e| e.into_inner())
}

/// Has a process make `these`; how many it made, and how it ended if not well.
fn child(these: &[usize], mut each: impl FnMut(usize, f64, bool)) -> (usize, Option<String>) {
    let list: Vec<String> = these.iter().map(usize::to_string).collect();
    let spawned = std::env::current_exe().and_then(|exe| {
        use std::os::windows::process::CommandExt;
        const IDLE_PRIORITY_CLASS: u32 = 0x40;
        Command::new(exe)
            .args(["warm", "--these", &list.join(",")])
            .stdin(Stdio::null())
            .stdout(Stdio::piped())
            .stderr(Stdio::null())
            .creation_flags(IDLE_PRIORITY_CLASS)
            .spawn()
    });
    let Ok(mut process) = spawned else { return (these.len(), None) };
    let Some(out) = process.stdout.take() else { return (these.len(), None) };
    let process = Mutex::new(process);
    let (heard, over) = (Mutex::new(Instant::now()), AtomicBool::new(false));
    let hung = AtomicBool::new(false);
    let mut made = 0;
    std::thread::scope(|s| {
        s.spawn(|| {
            while !over.load(Ordering::Relaxed) {
                std::thread::sleep(Duration::from_millis(500));
                if lock(&heard).elapsed() > LONGEST {
                    hung.store(true, Ordering::Relaxed);
                    let _ = lock(&process).kill();
                    return;
                }
            }
        });
        for line in BufReader::new(out).lines().map_while(Result::ok) {
            *lock(&heard) = Instant::now();
            let mut words = line.split(' ');
            if words.next() == Some("made")
                && let (Some(n), Some(ms), Some(there)) = (words.next(), words.next(), words.next())
                && let (Ok(n), Ok(ms)) = (n.parse(), ms.parse())
            {
                made += 1;
                each(n, ms, there == "1");
            }
        }
        over.store(true, Ordering::Relaxed);
    });
    let status = lock(&process).wait();
    let well = status.as_ref().is_ok_and(|s| s.success());
    if well {
        return (these.len(), None);
    }
    let why = if hung.load(Ordering::Relaxed) {
        format!("hung for {} s", LONGEST.as_secs())
    } else {
        status.map_or_else(|e| e.to_string(), |s| format!("{s}"))
    };
    (made, Some(why))
}

/// What such a process does.
fn make(dir: &Path, these: &str) -> Result<()> {
    let these: Vec<usize> = these.split(',').map(|n| n.parse().context("--these")).collect::<Result<_>>()?;
    let cfg = bravice_core::Config::load()?;
    bravice_hle::known_pipelines::use_translations(cfg.cache_subdir("shaders")?);
    let mut out = std::io::stdout();
    known::make(dir, &these, |n, came| {
        let told = match came {
            None => writeln!(out, "at {n}"),
            Some((ms, there)) => writeln!(out, "made {n} {ms:.2} {}", u8::from(there)),
        };
        if told.and_then(|()| out.flush()).is_err() {
            // Whoever asked is gone.
            std::process::exit(1);
        }
    });
    // Without what a run's end does (nothing to save, the host's threads).
    let _ = out.flush();
    std::process::exit(0)
}

/// A made pipeline's record: its translated output and state
/// (`known::fingerprints`), the card and the card's driver version.
fn done_fingerprint(per_pipeline: &str, card: &str, driver: i64) -> String {
    let mut h = blake3::Hasher::new();
    h.update(b"pipeline made v2\0");
    h.update(per_pipeline.as_bytes());
    h.update(card.as_bytes());
    h.update(&driver.to_le_bytes());
    h.finalize().to_hex().to_string()
}

/// The paths of the runtime the port's earlier runs were started with, as
/// the old records named them (lowercase): this one, and of each port folder
/// a log's first line names (`BRAVICE_MENU_PLAY=<folder>\scripts\...`), its
/// `target\release` and `target\diag` builds.
fn earlier_programs(this: &str) -> Vec<String> {
    let mut all = vec![this.to_owned()];
    let Some(logs) = std::env::var_os("LOCALAPPDATA").map(|d| PathBuf::from(d).join("bravice").join("logs")) else {
        return all;
    };
    let Ok(entries) = std::fs::read_dir(logs) else { return all };
    for entry in entries.flatten() {
        let Ok(file) = std::fs::File::open(entry.path()) else { continue };
        let mut first = String::new();
        if BufReader::new(file).take(16 << 10).read_line(&mut first).is_err() {
            continue;
        }
        for folder in play_folders(&first) {
            for build in ["release", "diag"] {
                let exe = format!(r"{folder}\target\{build}\bravice.exe").to_lowercase();
                if !all.contains(&exe) {
                    all.push(exe);
                }
            }
        }
    }
    all
}

/// The port folders a log's first line names by its play script.
fn play_folders(line: &str) -> Vec<String> {
    line.match_indices("BRAVICE_MENU_PLAY=")
        .filter_map(|(at, tag)| {
            let rest = &line[at + tag.len()..];
            let script = rest.split(" BRAVICE_").next()?.trim();
            let lower = script.to_lowercase();
            let cut = lower.rfind(r"\scripts\")?;
            Some(script[..cut].to_owned())
        })
        .collect()
}

/// For the game's count and the launcher's bar (Matport): "made total" (and "done" at the end)
/// in the file `BRAVICE_PROGRESS_FILE` names, written whole (another file renamed over it), so a
/// reader never sees half of it. Nothing without that variable.
fn progress(made: usize, total: usize, done: bool) {
    let Some(file) = std::env::var_os("BRAVICE_PROGRESS_FILE").map(std::path::PathBuf::from) else { return };
    let tmp = file.with_extension("tmp");
    let text = if done { format!("{made} {total} done\n") } else { format!("{made} {total}\n") };
    if std::fs::write(&tmp, text).is_ok() {
        let _ = std::fs::rename(&tmp, &file);
    }
}

#[cfg(test)]
mod tests {
    #[test]
    fn a_log_line_names_its_port_folder() {
        let line = r"# console=series-s BRAVICE_MENU_FILE=D:\a b\bravice-settings.txt BRAVICE_MENU_PLAY=D:\Downloads\BR (1)\port\scripts\play-foxhound.ps1 BRAVICE_MENU_RES=1440";
        assert_eq!(super::play_folders(line), vec![r"D:\Downloads\BR (1)\port".to_owned()]);
        assert!(super::play_folders("no such switch").is_empty());
    }

    #[test]
    fn the_record_names_the_driver_not_the_folder() {
        let a = super::done_fingerprint("p", "RTX", 1);
        assert_eq!(a, super::done_fingerprint("p", "RTX", 1));
        assert_ne!(a, super::done_fingerprint("p", "RTX", 2));
        assert_ne!(a, super::done_fingerprint("q", "RTX", 1));
    }
}
