//! What the runtime was called before it was BRAVIce (2026-12-01): the
//! VIctory names a player's machine may still hold.
//!
//! * Switches: every `VICTORY_<name>` in the environment that has no
//!   `BRAVICE_<name>` beside it is taken as that (settings files, shortcuts
//!   and `setx` made for earlier versions keep working).
//! * Files: `%LOCALAPPDATA%\victory` (translated shaders, the pipeline
//!   library, the SSD cache, the title's saves, logs) is moved to
//!   `%LOCALAPPDATA%\bravice` the first time, whole if the new folder is not
//!   there yet, else entry by entry for what it does not hold, so nothing is
//!   made again and no save is left behind. The same for `BRAVICE_HOME`'s
//!   folder named `victory` beside it, and for `victory.toml` in the working
//!   folder.
//!
//! The runtime is a fork of VIctory (github.com/Marvisak/VIctory,
//! GPL-3.0-or-later) and its forks; see the README for their credits.

use std::ffi::OsString;
use std::path::{Path, PathBuf};

/// The old prefix of switches and the new one.
pub const OLD_PREFIX: &str = "VICTORY_";
pub const NEW_PREFIX: &str = "BRAVICE_";

/// The switches whose names are part of the translations' key
/// (`bravice_gpu::shader_cache`), read there as `VICTORY_<name>`: the
/// translations a player has cached were made under those, and the key keeps
/// them ([`adopt_old_names`] sets each from its `BRAVICE_<name>`).
pub const KEYED_BY_OLD_NAME: [&str; 18] = [
    "WAVE_WIDE",
    "WAVE_DEEP_SKIPS",
    "WAVE_OWN_BITS",
    "WAVE_LOCAL",
    "F16_NEAREST",
    "FILTER_3D",
    "HELPER_OWN",
    "FIRSTLANE_OWN",
    "FIRST_HALF",
    "STRICT_JOINS",
    "MESH_OUTPUT_STRICT",
    "BVH_FENCES",
    "BVH_BOUNDS",
    "THREAD_TICKET",
    "WAVE_LOOP_SKIPS",
    "WATER_TILE_SLOTS",
    "LDS_LOOP_ATOMICS",
    "LDS_BOUNDS",
];

/// The switches to set: for each `VICTORY_<name>` in `vars` with no
/// `BRAVICE_<name>` there, `(BRAVICE_<name>, value)`.
pub fn adopted_switches(vars: impl IntoIterator<Item = (OsString, OsString)>) -> Vec<(OsString, OsString)> {
    let vars: Vec<(OsString, OsString)> = vars.into_iter().collect();
    let has = |name: &str| vars.iter().any(|(k, _)| k.to_str().is_some_and(|k| k.eq_ignore_ascii_case(name)));
    let mut out = Vec::new();
    for (k, v) in &vars {
        let Some(k) = k.to_str() else { continue };
        if k.len() <= OLD_PREFIX.len() || !k[..OLD_PREFIX.len()].eq_ignore_ascii_case(OLD_PREFIX) {
            continue;
        }
        let new = format!("{NEW_PREFIX}{}", &k[OLD_PREFIX.len()..]);
        if !has(&new) && !out.iter().any(|(n, _): &(OsString, OsString)| n.to_str() == Some(new.as_str())) {
            out.push((OsString::from(new), v.clone()));
        }
    }
    out
}

/// Moves `old` to `new`: whole if `new` is not there, else each entry of `old`
/// that `new` does not hold (folders merged the same way). What could not be
/// moved stays where it was. Returns how many entries were moved.
pub fn move_into(old: &Path, new: &Path) -> usize {
    if !old.is_dir() || same_place(old, new) {
        return 0;
    }
    // Renames only (instant on one drive), never a copy: copied file by file,
    // 270,000 translated shaders took minutes (2026-12-01).
    if !new.exists() {
        if let Some(parent) = new.parent() {
            let _ = std::fs::create_dir_all(parent);
        }
        if std::fs::rename(old, new).is_ok() {
            return 1;
        }
        // (A file in it held open: entry by entry, what can be renamed.)
        if std::fs::create_dir(new).is_err() {
            return 0;
        }
    }
    let Ok(entries) = std::fs::read_dir(old) else { return 0 };
    let mut moved = 0;
    for entry in entries.flatten() {
        let (from, to) = (entry.path(), new.join(entry.file_name()));
        if !to.exists() {
            moved += usize::from(std::fs::rename(&from, &to).is_ok());
        } else if from.is_dir() && to.is_dir() {
            moved += move_into(&from, &to);
        }
    }
    // An old folder left empty goes.
    let _ = std::fs::remove_dir(old);
    moved
}

fn same_place(a: &Path, b: &Path) -> bool {
    match (a.canonicalize(), b.canonicalize()) {
        (Ok(a), Ok(b)) => a == b,
        _ => false,
    }
}

/// The folders of ours under the user's local data: (old, new).
fn data_roots() -> Vec<(PathBuf, PathBuf)> {
    let mut roots = Vec::new();
    if let Some(base) = std::env::var_os("LOCALAPPDATA").map(PathBuf::from) {
        roots.push((base.join("victory"), base.join("bravice")));
    }
    // `setx VICTORY_HOME D:\victory` of an earlier guide: its files go to a
    // `bravice` folder beside it, unless BRAVICE_HOME names another.
    if let Some(home) = std::env::var_os("BRAVICE_HOME").filter(|v| !v.is_empty()).map(PathBuf::from)
        && let Some(old) = std::env::var_os("VICTORY_HOME").filter(|v| !v.is_empty()).map(PathBuf::from)
        && old != home
    {
        roots.push((old, home));
    }
    roots
}

/// Takes the old names in, once, at the start of a process (before any other
/// thread runs and before any switch is read): the switches, then the files.
/// A process that a process of ours started finds both done already.
pub fn adopt_old_names() {
    for (k, v) in adopted_switches(std::env::vars_os()) {
        // SAFETY: called first in `main`, before any thread of ours exists.
        unsafe { std::env::set_var(k, v) };
    }
    // The switches the translations' key names are read under their old names
    // (`bravice_gpu::shader_cache`: the key holds the name, and the cached
    // translations were made under it): each holds what its new one says.
    for suffix in KEYED_BY_OLD_NAME {
        let (new, old) = (format!("{NEW_PREFIX}{suffix}"), format!("{OLD_PREFIX}{suffix}"));
        // SAFETY: as above.
        match std::env::var_os(&new) {
            Some(value) => unsafe { std::env::set_var(&old, value) },
            None => unsafe { std::env::remove_var(&old) },
        }
    }
    // (BRAVICE_HOME now holds VICTORY_HOME's folder when only that was set,
    // so its files stay where they are.)
    for (old, new) in data_roots() {
        move_into(&old, &new);
    }
    let (old, new) = (Path::new("victory.toml"), Path::new("bravice.toml"));
    if old.is_file() && !new.exists() {
        let _ = std::fs::rename(old, new);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn os(pairs: &[(&str, &str)]) -> Vec<(OsString, OsString)> {
        pairs.iter().map(|(k, v)| (OsString::from(k), OsString::from(v))).collect()
    }

    #[test]
    fn old_switches_are_taken_unless_the_new_one_is_set() {
        let got = adopted_switches(os(&[
            ("VICTORY_DLSS", "1"),
            ("VICTORY_FRAMEGEN_X", "3"),
            ("BRAVICE_FRAMEGEN_X", "2"),
            ("PATH", "x"),
            ("VICTORY_", "nothing named"),
            ("victory_home", "D:\\v"),
        ]));
        let got: Vec<(String, String)> =
            got.into_iter().map(|(k, v)| (k.into_string().unwrap(), v.into_string().unwrap())).collect();
        assert_eq!(
            got,
            vec![("BRAVICE_DLSS".into(), "1".into()), ("BRAVICE_home".into(), "D:\\v".into())]
        );
    }

    /// The switches the translations' key reads under their old names are the
    /// ones [`KEYED_BY_OLD_NAME`] keeps in step, and the key's own words are
    /// the old ones: a translation cached before the rename is found again.
    #[test]
    fn the_translations_key_keeps_the_old_names() {
        let source = include_str!("../../bravice-gpu/src/shader_cache.rs");
        for suffix in KEYED_BY_OLD_NAME {
            assert!(source.contains(&format!("\"VICTORY_{suffix}\",")), "{suffix} is not read under its old name");
        }
        for words in ["b\"VICTORY_EARLY_DEPTH=1\"", "b\"VICTORY_BVH_NO_HIT=1\\0\"", "b\"VICTORY_WAVE_EXACT: the paired form"] {
            assert!(source.contains(words), "{words}");
        }
    }

    #[test]
    fn a_folder_is_moved_whole_or_merged() {
        let base = std::env::temp_dir().join(format!("bravice-compat-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&base);
        let (old, new) = (base.join("victory"), base.join("bravice"));
        std::fs::create_dir_all(old.join("cache/shaders")).unwrap();
        std::fs::write(old.join("cache/shaders/a.bin"), b"a").unwrap();
        std::fs::write(old.join("saves.dat"), b"s").unwrap();
        // Whole.
        assert_eq!(move_into(&old, &new), 1);
        assert!(new.join("cache/shaders/a.bin").is_file() && !old.exists());
        // Merged: the new folder has logs already, the old one came back.
        std::fs::create_dir_all(old.join("cache/shaders")).unwrap();
        std::fs::write(old.join("cache/shaders/b.bin"), b"b").unwrap();
        std::fs::write(old.join("cache/shaders/a.bin"), b"old a").unwrap();
        std::fs::create_dir_all(new.join("logs")).unwrap();
        std::fs::create_dir_all(old.join("data")).unwrap();
        assert_eq!(move_into(&old, &new), 2);
        assert!(new.join("cache/shaders/b.bin").is_file() && new.join("data").is_dir());
        // What the new folder held already is kept as it was.
        assert_eq!(std::fs::read(new.join("cache/shaders/a.bin")).unwrap(), b"a");
        let _ = std::fs::remove_dir_all(&base);
    }
}
