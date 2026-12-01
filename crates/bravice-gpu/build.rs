//! Fingerprints the shader translator, so that cached translations
//! (`src/shader_cache.rs`) last until the translator itself changes and not
//! only until the next build of anything.

use std::path::{Path, PathBuf};

fn files(dir: &Path, out: &mut Vec<PathBuf>) {
    for entry in std::fs::read_dir(dir).into_iter().flatten().flatten() {
        let path = entry.path();
        if path.is_dir() {
            files(&path, out);
        } else {
            out.push(path);
        }
    }
}

fn main() {
    let here = PathBuf::from(std::env::var_os("CARGO_MANIFEST_DIR").unwrap_or_default());
    let crates = here.join("..");
    let root = crates.join("..");
    // The translator, what it is built from, and the form entries are kept in.
    let mut all = vec![
        crates.join("bravice-shader/Cargo.toml"),
        here.join("src/shader_cache.rs"),
        root.join("Cargo.lock"),
        root.join("rust-toolchain.toml"),
    ];
    let source = crates.join("bravice-shader/src");
    println!("cargo:rerun-if-changed={}", source.display());
    files(&source, &mut all);
    all.sort();
    let mut hash = blake3::Hasher::new();
    for path in &all {
        println!("cargo:rerun-if-changed={}", path.display());
        // Names and line endings as they are in every checkout.
        let name = path.file_name().unwrap_or_default().to_string_lossy().into_owned();
        let bytes: Vec<u8> = std::fs::read(path).unwrap_or_default().into_iter().filter(|&b| b != 13).collect();
        let bytes = as_before_the_rename(&bytes, name == "Cargo.lock");
        hash.update(name.as_bytes());
        hash.update(&(bytes.len() as u64).to_le_bytes());
        hash.update(&bytes);
    }
    println!("cargo:rerun-if-changed=build.rs");
    println!("cargo:rustc-env=BRAVICE_TRANSLATOR={}", hash.finalize().to_hex());
    // (A check of the form below: BRAVICE_TRANSLATOR_DUMP=<folder> writes the files as hashed.)
    if let Some(dump) = std::env::var_os("BRAVICE_TRANSLATOR_DUMP") {
        let dump = PathBuf::from(dump);
        let _ = std::fs::create_dir_all(&dump);
        for path in &all {
            let name = path.file_name().unwrap_or_default().to_string_lossy().into_owned();
            let bytes: Vec<u8> = std::fs::read(path).unwrap_or_default().into_iter().filter(|&b| b != 13).collect();
            let _ = std::fs::write(dump.join(&name), as_before_the_rename(&bytes, name == "Cargo.lock"));
        }
    }
}

/// The translator's files as they read before the runtime was renamed from VIctory to BRAVIce
/// (2026-12-01): the names put back, and `Cargo.lock`'s packages and dependency lists sorted again
/// as Cargo sorts them. The rename changed nothing of what the translator does, and the
/// fingerprint stays what it was: the 270,000 translations a player has cached are not made again.
fn as_before_the_rename(bytes: &[u8], lock: bool) -> Vec<u8> {
    let text = String::from_utf8_lossy(bytes)
        .replace("bravice", "victory")
        .replace("BRAVICE", "VICTORY")
        .replace("BRAVIce", "VIctory");
    if !lock {
        return text.into_bytes();
    }
    // Blocks: what comes before the first package, then each `[[package]]` with what follows it.
    let mut blocks: Vec<String> = Vec::new();
    let mut head = String::new();
    for line in text.split_inclusive('\n') {
        if line.starts_with("[[package]]") {
            blocks.push(String::new());
        }
        match blocks.last_mut() {
            Some(block) => block.push_str(line),
            None => head.push_str(line),
        }
    }
    // Inside each, a dependency list sorted.
    for block in &mut blocks {
        let mut out = String::new();
        let mut list: Option<Vec<&str>> = None;
        for line in block.split_inclusive('\n') {
            match &mut list {
                Some(entries) if line.starts_with(']') => {
                    entries.sort_unstable();
                    entries.iter().for_each(|e| out.push_str(e));
                    out.push_str(line);
                    list = None;
                }
                Some(entries) => entries.push(line),
                None => {
                    out.push_str(line);
                    if line.trim_end().ends_with("= [") {
                        list = Some(Vec::new());
                    }
                }
            }
        }
        *block = out;
    }
    // The packages by name (a stable sort: versions of one name keep their order). The last
    // block holds the file's end; each block ends in the blank line before the next.
    let name = |b: &str| b.lines().find_map(|l| l.strip_prefix("name = ")).unwrap_or_default().to_owned();
    for block in &mut blocks {
        while block.ends_with("\n\n") {
            block.pop();
        }
    }
    blocks.sort_by_key(|b| name(b));
    let mut out = head;
    out.push_str(&blocks.join("\n"));
    out.into_bytes()
}
