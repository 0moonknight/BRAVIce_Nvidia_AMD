//! The SSD cache of unpacked streaming reads (`VICTORY_SSD_CACHE=1`).
//!
//! Most of what the title streams (terrain, props, textures) is zlib and/or
//! BCPack data its DirectStorage requests unpack; here that is processor
//! work, on workers beside a title already bound by the processor. The
//! first time a request of a file is unpacked, its result is also written
//! to this cache, on the SSD, by a writer thread of its own; the next time
//! (the same file, offset, sizes and options) the unpacked bytes are read
//! straight into the destination: one read of the SSD and no unpacking.
//!
//! On disk (`VICTORY_SSD_CACHE_DIR`, else `%LOCALAPPDATA%\victory\ssd-cache`):
//! segments `seg-<n>.bin` of up to 1 GiB, appended to, and `index.bin`, a
//! header then a record per entry. At most `VICTORY_SSD_CACHE_GB` (16, 1 to
//! 512) is kept: past it the oldest segment goes, with its entries. A
//! record is written after its bytes; at start, records whose segment is
//! gone or shorter than they say are dropped and the index is written anew.
//! Nothing here ever holds up a request: a write that finds 256 MiB queued
//! already is left out, and a read that fails falls back to unpacking.

use std::collections::{BTreeMap, HashMap};
use std::fs::{File, OpenOptions};
use std::hash::{Hash, Hasher};
use std::io::{Read, Write};
use std::os::windows::fs::{FileExt, OpenOptionsExt};
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, AtomicUsize, Ordering::Relaxed};
use std::sync::mpsc::{Receiver, RecvTimeoutError, SyncSender};
use std::sync::{Arc, OnceLock, RwLock};
use std::time::{Duration, Instant};

const MAGIC: &[u8; 8] = b"VSSDC001";
const RECORD: usize = 32;
const SEGMENT: u64 = 1 << 30;
const QUEUED_MAX: u64 = 256 << 20;
/// Requests whose unpacked size is outside this are not kept.
const SMALLEST: u32 = 4 << 10;
const LARGEST: u32 = 64 << 20;
/// Read handles per segment: a synchronous handle does one read at a time.
const HANDLES: usize = 8;

const SHARE_ALL: u32 = 1 | 2 | 4; // FILE_SHARE_READ | WRITE | DELETE

/// Where an entry's bytes are.
#[derive(Clone, Copy)]
struct Entry {
    segment: u32,
    at: u64,
    len: u32,
}

struct Segment {
    handles: Vec<File>,
}

struct Pending {
    key: u128,
    data: Vec<u8>,
}

pub(super) struct Cache {
    dir: PathBuf,
    budget: u64,
    index: RwLock<HashMap<u128, Entry>>,
    segments: RwLock<BTreeMap<u32, Arc<Segment>>>,
    sender: SyncSender<Pending>,
    queued: AtomicU64,
    /// Another run holds the folder (`lock`): entries are read, none written.
    read_only: bool,
    /// Held for the run: the folder is this run's to write.
    _lock: Option<File>,
    /// Hits, their bytes, misses (kept for later), left out (queue full), stored, stored bytes, failed reads.
    counts: [AtomicU64; 7],
}

/// The cache, if `VICTORY_SSD_CACHE=1` and its folder could be made.
pub(super) fn get() -> Option<&'static Cache> {
    static CACHE: OnceLock<Option<&'static Cache>> = OnceLock::new();
    *CACHE.get_or_init(|| {
        if !std::env::var("VICTORY_SSD_CACHE").is_ok_and(|v| v.trim() == "1") {
            return None;
        }
        match open() {
            Ok(cache) => Some(cache),
            Err(error) => {
                tracing::warn!(%error, "ssd cache: could not be opened; streaming unpacks as before");
                None
            }
        }
    })
}

/// A key for the file at `path`: its name, size and last write.
pub(super) fn file_key(path: &str, file: &File) -> u64 {
    let mut hasher = std::hash::DefaultHasher::new();
    path.to_lowercase().hash(&mut hasher);
    if let Ok(meta) = file.metadata() {
        meta.len().hash(&mut hasher);
        if let Ok(time) = meta.modified() {
            time.hash(&mut hasher);
        }
    }
    hasher.finish()
}

/// The key of a request of the file keyed `file`: 128 bits, from two hashes.
pub(super) fn request_key(file: u64, offset: u64, source: u32, destination: u32, intermediate: u32, options: u64) -> Option<u128> {
    if !(SMALLEST..=LARGEST).contains(&destination) {
        return None;
    }
    let half = |salt: u64| {
        let mut hasher = std::hash::DefaultHasher::new();
        (salt, file, offset, source, destination, intermediate, options).hash(&mut hasher);
        hasher.finish()
    };
    Some(u128::from(half(0x5353_4443)) << 64 | u128::from(half(0x7669_6374)))
}

fn this_thread() -> usize {
    static NEXT: AtomicUsize = AtomicUsize::new(0);
    thread_local! { static ME: usize = NEXT.fetch_add(1, Relaxed); }
    ME.with(|&me| me)
}

impl Cache {
    /// Fills `out` (exactly the entry's length) with the entry of `key`;
    /// `false` if there is none of that length or reading it failed.
    pub(super) fn read(&self, key: u128, out: &mut [u8]) -> bool {
        let Some(entry) = self.index.read().unwrap_or_else(|e| e.into_inner()).get(&key).copied() else {
            return false;
        };
        if entry.len as usize != out.len() {
            return false;
        }
        let Some(segment) = self.segments.read().unwrap_or_else(|e| e.into_inner()).get(&entry.segment).cloned() else {
            return false;
        };
        let file = &segment.handles[this_thread() % segment.handles.len()];
        let mut done = 0;
        while done < out.len() {
            match file.seek_read(&mut out[done..], entry.at + done as u64) {
                Ok(0) | Err(_) => {
                    self.counts[6].fetch_add(1, Relaxed);
                    return false;
                }
                Ok(n) => done += n,
            }
        }
        self.counts[0].fetch_add(1, Relaxed);
        self.counts[1].fetch_add(out.len() as u64, Relaxed);
        true
    }

    /// Whether a request of `key` is worth keeping (not kept yet).
    pub(super) fn wants(&self, key: u128) -> bool {
        !self.index.read().unwrap_or_else(|e| e.into_inner()).contains_key(&key)
    }

    /// Queues `data` to be written for `key`; left out if too much waits.
    pub(super) fn store(&self, key: u128, data: Vec<u8>) {
        self.counts[2].fetch_add(1, Relaxed);
        if self.read_only {
            self.counts[3].fetch_add(1, Relaxed);
            return;
        }
        let len = data.len() as u64;
        if self.queued.fetch_add(len, Relaxed) + len > QUEUED_MAX || self.sender.try_send(Pending { key, data }).is_err() {
            self.queued.fetch_sub(len, Relaxed);
            self.counts[3].fetch_add(1, Relaxed);
        }
    }
}

fn segment_path(dir: &std::path::Path, n: u32) -> PathBuf {
    dir.join(format!("seg-{n:06}.bin"))
}

fn open_shared(path: &std::path::Path, write: bool) -> std::io::Result<File> {
    OpenOptions::new().read(true).write(write).create(write).share_mode(SHARE_ALL).open(path)
}

fn open_segment(dir: &std::path::Path, n: u32) -> std::io::Result<Segment> {
    let path = segment_path(dir, n);
    let handles = (0..HANDLES).map(|_| open_shared(&path, false)).collect::<std::io::Result<Vec<_>>>()?;
    Ok(Segment { handles })
}

fn record(key: u128, entry: Entry) -> [u8; RECORD] {
    let mut r = [0u8; RECORD];
    r[..16].copy_from_slice(&key.to_le_bytes());
    r[16..20].copy_from_slice(&entry.segment.to_le_bytes());
    r[20..28].copy_from_slice(&entry.at.to_le_bytes());
    r[28..32].copy_from_slice(&entry.len.to_le_bytes());
    r
}

fn parse(r: &[u8]) -> (u128, Entry) {
    let n = |a: usize, b: usize| r[a..b].iter().rev().fold(0u128, |v, &x| v << 8 | u128::from(x));
    (n(0, 16), Entry { segment: n(16, 20) as u32, at: n(20, 28) as u64, len: n(28, 32) as u32 })
}

/// Reads what the folder holds (dropping what does not hold up), writes
/// the index anew and starts the writer.
fn open() -> std::io::Result<&'static Cache> {
    let dir = std::env::var_os("VICTORY_SSD_CACHE_DIR").map(PathBuf::from).unwrap_or_else(|| {
        std::env::var_os("LOCALAPPDATA").map_or_else(|| PathBuf::from("ssd-cache"), |d| PathBuf::from(d).join("victory").join("ssd-cache"))
    });
    std::fs::create_dir_all(&dir)?;
    let budget = std::env::var("VICTORY_SSD_CACHE_GB")
        .ok()
        .and_then(|v| v.trim().parse::<u64>().ok())
        .map_or(16, |gb| gb.clamp(1, 512))
        << 30;
    // One run writes the folder at a time (a preload and a game, or two games, may run together):
    // the first holds `lock`; another reads what is there and writes nothing.
    let lock = OpenOptions::new().write(true).create(true).truncate(false).share_mode(0).open(dir.join("lock")).ok();
    let read_only = lock.is_none();
    // The segments there, by number, and their lengths.
    let mut lengths = BTreeMap::new();
    for item in std::fs::read_dir(&dir)?.flatten() {
        let name = item.file_name().to_string_lossy().into_owned();
        if let Some(n) = name.strip_prefix("seg-").and_then(|s| s.strip_suffix(".bin")).and_then(|s| s.parse::<u32>().ok()) {
            // From the file, not the folder listing: that one lags for files still open.
            lengths.insert(n, std::fs::metadata(item.path()).map_or(0, |m| m.len()));
        }
    }
    let mut index = HashMap::new();
    let mut bytes = Vec::new();
    let valid = File::open(dir.join("index.bin")).and_then(|mut f| f.read_to_end(&mut bytes)).is_ok() && bytes.starts_with(MAGIC);
    if valid {
        for r in bytes[MAGIC.len()..].chunks_exact(RECORD) {
            let (key, entry) = parse(r);
            if lengths.get(&entry.segment).is_some_and(|&len| entry.at + u64::from(entry.len) <= len) {
                index.insert(key, entry);
            }
        }
    } else if read_only {
        return Err(std::io::Error::other("the folder is another run's and its index unreadable"));
    } else {
        // Another format, or none: nothing of what is there can be trusted.
        for &n in lengths.keys() {
            let _ = std::fs::remove_file(segment_path(&dir, n));
        }
        lengths.clear();
    }
    let mut out = Vec::with_capacity(MAGIC.len() + index.len() * RECORD);
    out.extend_from_slice(MAGIC);
    for (&key, &entry) in &index {
        out.extend_from_slice(&record(key, entry));
    }
    if !read_only {
        std::fs::write(dir.join("index.tmp"), &out)?;
        std::fs::rename(dir.join("index.tmp"), dir.join("index.bin"))?;
    }
    let mut segments = BTreeMap::new();
    for &n in lengths.keys() {
        if let Ok(segment) = open_segment(&dir, n) {
            segments.insert(n, Arc::new(segment));
        }
    }
    let (sender, receiver) = std::sync::mpsc::sync_channel(4096);
    let on_disk: u64 = lengths.values().sum();
    let cache: &'static Cache = Box::leak(Box::new(Cache {
        dir: dir.clone(),
        budget,
        index: RwLock::new(index),
        segments: RwLock::new(segments),
        sender,
        queued: AtomicU64::new(0),
        read_only,
        _lock: lock,
        counts: Default::default(),
    }));
    tracing::info!(
        dir = %dir.display(),
        entries = cache.index.read().unwrap_or_else(|e| e.into_inner()).len(),
        on_disk_mb = on_disk >> 20,
        budget_gb = budget >> 30,
        read_only,
        "ssd cache: unpacked streaming reads kept on the SSD (VICTORY_SSD_CACHE)"
    );
    std::thread::Builder::new().name("ssd cache writer".into()).spawn(move || writer(cache, receiver, lengths))?;
    Ok(cache)
}

/// The writer: appends entries, rolls segments, keeps to the budget and
/// sums up every 30 s.
fn writer(cache: &'static Cache, receiver: Receiver<Pending>, mut lengths: BTreeMap<u32, u64>) {
    #[cfg(windows)]
    {
        use windows_sys::Win32::System::Threading::{GetCurrentThread, SetThreadPriority};
        // SAFETY: this thread's own priority (below normal).
        unsafe { SetThreadPriority(GetCurrentThread(), -1) };
    }
    let dir = cache.dir.clone();
    let mut index_file = match OpenOptions::new().append(true).share_mode(SHARE_ALL).open(dir.join("index.bin")) {
        Ok(f) => f,
        Err(error) => {
            tracing::warn!(%error, "ssd cache: the index cannot be written; nothing more is kept");
            return;
        }
    };
    let mut current: Option<(u32, File, u64)> = None;
    let mut last_line = Instant::now();
    loop {
        let pending = match receiver.recv_timeout(Duration::from_secs(5)) {
            Ok(p) => Some(p),
            Err(RecvTimeoutError::Timeout) => None,
            Err(RecvTimeoutError::Disconnected) => return,
        };
        if let Some(Pending { key, data }) = pending {
            cache.queued.fetch_sub(data.len() as u64, Relaxed);
            if cache.wants(key) {
                // The segment written to: the last, unless full.
                if current.as_ref().is_none_or(|&(_, _, len)| len + data.len() as u64 > SEGMENT) {
                    let n = lengths.keys().next_back().map_or(0, |&n| if lengths[&n] + data.len() as u64 > SEGMENT { n + 1 } else { n });
                    let opened = open_shared(&segment_path(&dir, n), true).and_then(|f| {
                        let len = f.metadata()?.len();
                        if !cache.segments.read().unwrap_or_else(|e| e.into_inner()).contains_key(&n) {
                            let segment = open_segment(&dir, n)?;
                            cache.segments.write().unwrap_or_else(|e| e.into_inner()).insert(n, Arc::new(segment));
                        }
                        Ok((n, f, len))
                    });
                    match opened {
                        Ok(c) => {
                            lengths.insert(c.0, c.2);
                            current = Some(c);
                        }
                        Err(error) => {
                            tracing::warn!(%error, "ssd cache: a segment cannot be opened; nothing more is kept");
                            return;
                        }
                    }
                }
                if let Some((n, file, len)) = current.as_mut() {
                    let entry = Entry { segment: *n, at: *len, len: data.len() as u32 };
                    if file.seek_write(&data, *len).is_ok() && index_file.write_all(&record(key, entry)).is_ok() {
                        *len += data.len() as u64;
                        lengths.insert(*n, *len);
                        cache.index.write().unwrap_or_else(|e| e.into_inner()).insert(key, entry);
                        cache.counts[4].fetch_add(1, Relaxed);
                        cache.counts[5].fetch_add(data.len() as u64, Relaxed);
                    }
                }
                // Over the budget: the oldest segments go.
                while lengths.values().sum::<u64>() > cache.budget && lengths.len() > 1 {
                    let Some((&oldest, _)) = lengths.iter().next() else { break };
                    lengths.remove(&oldest);
                    cache.index.write().unwrap_or_else(|e| e.into_inner()).retain(|_, e| e.segment != oldest);
                    cache.segments.write().unwrap_or_else(|e| e.into_inner()).remove(&oldest);
                    let _ = std::fs::remove_file(segment_path(&dir, oldest));
                }
            }
        }
        if last_line.elapsed() >= Duration::from_secs(30) {
            let c = cache.counts.each_ref().map(|n| n.swap(0, Relaxed));
            if c.iter().any(|&n| n != 0) {
                tracing::info!(
                    "ssd cache, last {:.0} s: {} reads served from the SSD ({} MB, no unpacking), {} unpacked and kept for later \
                     ({} written, {} MB; {} left out, the writer behind), {} reads of it failed (unpacked instead); on the SSD \
                     {} MB of {} GB in {} entries",
                    last_line.elapsed().as_secs_f64(),
                    c[0],
                    c[1] >> 20,
                    c[2],
                    c[4],
                    c[5] >> 20,
                    c[3],
                    c[6],
                    lengths.values().sum::<u64>() >> 20,
                    cache.budget >> 30,
                    cache.index.read().unwrap_or_else(|e| e.into_inner()).len()
                );
            }
            last_line = Instant::now();
        }
    }
}

#[cfg(test)]
mod tests {
    #[test]
    fn a_record_reads_back() {
        let entry = super::Entry { segment: 7, at: 0x12_3456_789a, len: 0x00ab_cdef };
        let key = 0x0102_0304_0506_0708_090a_0b0c_0d0e_0f10u128;
        let (k, e) = super::parse(&super::record(key, entry));
        assert_eq!((k, e.segment, e.at, e.len), (key, 7, 0x12_3456_789a, 0x00ab_cdef));
    }

    /// Kept, read back, and still there for the next run (opened again).
    #[test]
    fn stored_bytes_read_back_and_survive_a_restart() {
        let dir = std::env::temp_dir().join(format!("victory-ssd-cache-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        // SAFETY: no other test reads this variable.
        unsafe { std::env::set_var("VICTORY_SSD_CACHE_DIR", &dir) };
        let data: Vec<u8> = (0..70_000u32).map(|i| (i * 7 % 251) as u8).collect();
        let key = super::request_key(9, 123, 1000, data.len() as u32, 0, 2).unwrap();
        let cache = super::open().unwrap();
        assert!(cache.wants(key));
        cache.store(key, data.clone());
        let mut out = vec![0u8; data.len()];
        let deadline = std::time::Instant::now() + std::time::Duration::from_secs(10);
        while !cache.read(key, &mut out) {
            assert!(std::time::Instant::now() < deadline, "never written");
            std::thread::sleep(std::time::Duration::from_millis(20));
        }
        assert_eq!(out, data);
        assert!(!cache.wants(key));
        let again = super::open().unwrap();
        // The first open holds the folder: this one (as a second run would) only reads.
        assert!(!cache.read_only && again.read_only);
        let mut out = vec![0u8; data.len()];
        assert!(again.read(key, &mut out));
        assert_eq!(out, data);
        // A wrong length is no hit.
        assert!(!again.read(key, &mut [0u8; 10]));
    }

    #[test]
    fn keys_differ_by_offset_and_skip_small_requests() {
        let a = super::request_key(1, 0, 10, 65536, 0, 2);
        let b = super::request_key(1, 4096, 10, 65536, 0, 2);
        assert!(a.is_some() && a != b);
        assert!(super::request_key(1, 0, 10, 100, 0, 2).is_none());
    }
}
