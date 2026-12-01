//! AMD FidelityFX for PC in place of the title's console one (`BRAVICE_FSR_PC=1`; Matport,
//! after eikkapine/victory-amd's `bravice-hle` FidelityFX module, GPL-3.0): the title's five
//! FidelityFX calls (`crate`'s users bind them in `bravice-hle`) are served by
//! `amd_fidelityfx_upscaler_dx12.dll` from `BRAVICE_FIDELITYFX_DIR`, on the host GPU. It offers
//! FSR 4.1.2 where the card and driver have it (AMD Radeon RX 9000, and RX 6000/7000 with
//! recent drivers) and FSR 3.1 on any other D3D12 card (`BRAVICE_FSR_VERSION=3`: 3.1 always).
//!
//! The title's own upscaler is then never made: beside our FSR 3 frame generation it stopped
//! the title on a check (+0x2219650). So frame generation runs without DLSS too: each host
//! upscale notes its depth and motion vectors for the present (`super::note`), as DLSS's does.
//!
//! Only the upscaler: a context of any other effect is refused (the title makes none). The
//! console-specific parts are translated: the backend description names the host device, a
//! dispatch names the title's list (recorded where the list is translated,
//! `crate::list::external`) and the host copies of its textures in the states it gives.

use std::collections::BTreeMap;
use std::ffi::{CStr, c_char, c_void};
use std::path::Path;
use std::ptr::{null, null_mut};
use std::sync::atomic::Ordering::Relaxed;
use std::sync::{Arc, Mutex, OnceLock};

use windows::Win32::Graphics::Direct3D12::ID3D12Device;
use windows::core::Interface;

use super::{Library, Upscale};
use crate::object::Object;

/// The PC build's upscaler, which has the five functions itself.
pub const DLL: &str = "amd_fidelityfx_upscaler_dx12.dll";

// Return codes.
const OK: u32 = 0;
const UNKNOWN_TYPE: u32 = 2;
const NO_PROVIDER: u32 = 4;
const PARAMETER: u32 = 6;

// Description types.
const CREATE_UPSCALE: u64 = 0x1_0000;
const DISPATCH_UPSCALE: u64 = 0x1_0001;
const CONSOLE_BACKEND: u64 = 0x100_0002;
const HOST_BACKEND: u64 = 2;
const GET_VERSIONS: u64 = 4;
const OVERRIDE_VERSION: u64 = 5;
const GET_PROVIDER_VERSION: u64 = 6;
const MEMORY_USAGE_WITH_DEVICE: u64 = 0x1_0009;
const DISPLAY_RESOLUTION_MOTION_VECTORS: u32 = 1 << 1;

#[repr(C)]
#[derive(Clone, Copy)]
struct Header {
    kind: u64,
    next: *mut Header,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct CreateUpscale {
    header: Header,
    flags: u32,
    max_render: [u32; 2],
    max_output: [u32; 2],
    message: usize,
}

#[repr(C)]
struct Backend {
    header: Header,
    device: *mut c_void,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct Resource {
    resource: *mut c_void,
    description: [u32; 8],
    state: u32,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct DispatchUpscale {
    header: Header,
    list: *mut c_void,
    resources: [Resource; 7],
    jitter: [f32; 2],
    motion_scale: [f32; 2],
    render_size: [u32; 2],
    upscale_size: [u32; 2],
    settings: [u32; 10],
}

const _: () = assert!(size_of::<CreateUpscale>() == 0x30);
const _: () = assert!(size_of::<Resource>() == 0x30);
const _: () = assert!(size_of::<DispatchUpscale>() == 0x1b0);

#[repr(C)]
#[derive(Clone, Copy)]
struct GetVersions {
    header: Header,
    create_kind: u64,
    device: *mut c_void,
    count: *mut u64,
    ids: *mut u64,
    names: *mut *const c_char,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct MemoryUsageWithDevice {
    header: Header,
    device: *mut c_void,
    max_render: [u32; 2],
    max_output: [u32; 2],
    flags: u32,
    usage: *mut c_void,
}

#[repr(C)]
struct ProviderVersion {
    header: Header,
    id: u64,
    name: *const c_char,
}

#[repr(C)]
struct OverrideVersion {
    header: Header,
    id: u64,
}

type Create = unsafe extern "C" fn(*mut *mut c_void, *mut Header, *const c_void) -> u32;
type Destroy = unsafe extern "C" fn(*mut *mut c_void, *const c_void) -> u32;
/// Configure, query and dispatch.
type Call = unsafe extern "C" fn(*mut *mut c_void, *mut Header) -> u32;

struct Host {
    _library: Library,
    create: Create,
    destroy: Destroy,
    configure: Call,
    query: Call,
    dispatch: Call,
    device: ID3D12Device,
    provider_id: u64,
    /// The provider's version as the SDK names it (`4.1.2`, `3.1.5`).
    provider_name: String,
}

// SAFETY: D3D12 devices are free-threaded; the rest is code.
unsafe impl Send for Host {}
// SAFETY: as above.
unsafe impl Sync for Host {}

static HOST: OnceLock<Host> = OnceLock::new();

/// A context made on the host, and what must live as long as it.
struct Context {
    /// Recording and destruction, one at a time; `false` once destroyed.
    live: Mutex<bool>,
    first_dispatch: std::sync::Once,
    /// The FidelityFX API wants the creation chain's pointers live until destroy.
    creation: CreateChain,
}

struct CreateChain {
    description: Box<CreateUpscale>,
    _backend: Box<Backend>,
    _version: Box<OverrideVersion>,
}

// SAFETY: after creation the boxed descriptions are only read.
unsafe impl Send for CreateChain {}
// SAFETY: as above.
unsafe impl Sync for CreateChain {}

static CONTEXTS: Mutex<BTreeMap<usize, Arc<Context>>> = Mutex::new(BTreeMap::new());

macro_rules! once {
    ($level:ident, $($arg:tt)*) => {{
        static ONCE: std::sync::Once = std::sync::Once::new();
        ONCE.call_once(|| tracing::$level!($($arg)*));
    }};
}

/// Whether the title's FidelityFX is to be served by the PC build (`BRAVICE_FSR_PC=1`).
pub fn asked() -> bool {
    std::env::var_os("BRAVICE_FSR_PC").is_some_and(|v| v == "1")
}

/// Loads the PC upscaler from `dir` (its signature checked first) and picks its version for the
/// host GPU; makes the host device. Call before the title's imports are bound. Fails soft.
pub fn init(dir: &Path) -> bool {
    match load(dir) {
        Ok(host) => {
            let version = host.provider_name.clone();
            let _ = HOST.set(host);
            if is_fsr_4(&version) {
                tracing::info!(folder = %dir.display(), version, "FidelityFX: the title's upscaling is AMD FSR 4 on the host (BRAVICE_FSR_PC)");
            } else {
                tracing::info!(
                    folder = %dir.display(),
                    version,
                    "FidelityFX: the title's upscaling is AMD FSR 3.1 on the host (BRAVICE_FSR_PC; FSR 4 is not offered for this card and driver)"
                );
            }
            true
        }
        Err(why) => {
            tracing::warn!(folder = %dir.display(), "FidelityFX for PC (BRAVICE_FSR_PC): {why}; the title's own upscaling runs");
            false
        }
    }
}

/// Whether the PC build serves the title's FidelityFX.
pub fn serving() -> bool {
    HOST.get().is_some()
}

/// The FSR major version serving the title (4 or 3), 0 if none: for the stats panel.
pub fn version() -> u8 {
    HOST.get().map_or(0, |h| if is_fsr_4(&h.provider_name) { 4 } else { 3 })
}

fn load(dir: &Path) -> Result<Host, String> {
    use windows_sys::Win32::System::LibraryLoader::{
        GetProcAddress, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR, LOAD_LIBRARY_SEARCH_SYSTEM32, LoadLibraryExW,
    };
    let path = std::path::absolute(dir.join(DLL)).map_err(|e| e.to_string())?;
    if !path.is_file() {
        return Err(format!("{} is missing", path.display()));
    }
    super::verify_signature(&path)?;
    let wide = super::wide(&path);
    // Its own folder and System32 only, never the current folder.
    // SAFETY: a NUL-terminated full path.
    let module = unsafe { LoadLibraryExW(wide.as_ptr(), null_mut(), LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32) };
    if module.is_null() {
        return Err(format!("{DLL} did not load ({})", std::io::Error::last_os_error()));
    }
    let library = Library(module);
    let find = |name: &CStr| {
        // SAFETY: a loaded module and a NUL-terminated name.
        unsafe { GetProcAddress(module, name.as_ptr().cast()) }
            .map(|f| f as *const c_void)
            .ok_or_else(|| format!("{DLL} has no {}", name.to_string_lossy()))
    };
    let device = crate::host::host().map(|h| h.device.clone()).ok_or("there is no host GPU")?;
    // SAFETY: the API's exports, with their signatures.
    let query = unsafe { std::mem::transmute::<*const c_void, Call>(find(c"ffxQuery")?) };
    let (provider_id, provider_name) = select_version(query, &device)?;
    // SAFETY: as above.
    unsafe {
        Ok(Host {
            create: std::mem::transmute::<*const c_void, Create>(find(c"ffxCreateContext")?),
            destroy: std::mem::transmute::<*const c_void, Destroy>(find(c"ffxDestroyContext")?),
            configure: std::mem::transmute::<*const c_void, Call>(find(c"ffxConfigure")?),
            query,
            dispatch: std::mem::transmute::<*const c_void, Call>(find(c"ffxDispatch")?),
            _library: library,
            device,
            provider_id,
            provider_name,
        })
    }
}

fn is_fsr_4(name: &str) -> bool {
    name.starts_with("4.")
}

/// The upscaler versions the SDK offers the host GPU, and the one to use.
fn select_version(query_fn: Call, device: &ID3D12Device) -> Result<(u64, String), String> {
    let mut count = 0u64;
    let mut query = GetVersions {
        header: Header { kind: GET_VERSIONS, next: null_mut() },
        create_kind: CREATE_UPSCALE,
        device: device.as_raw(),
        count: &mut count,
        ids: null_mut(),
        names: null_mut(),
    };
    // SAFETY: a version query naming the host device.
    let code = unsafe { query_fn(null_mut(), &mut query.header) };
    if code != OK || count == 0 {
        return Err(format!("it offers no upscaler for this card (code {code})"));
    }
    let mut names = vec![null::<c_char>(); count as usize];
    let mut ids = vec![0u64; names.len()];
    query.names = names.as_mut_ptr();
    query.ids = ids.as_mut_ptr();
    // SAFETY: as above, with room for `count` of each.
    let code = unsafe { query_fn(null_mut(), &mut query.header) };
    if code != OK {
        return Err(format!("its upscaler versions could not be asked (code {code})"));
    }
    let mut offered = Vec::new();
    for (id, name) in ids.into_iter().zip(names).take(count as usize) {
        if !name.is_null() {
            // SAFETY: a NUL-terminated name the SDK keeps.
            offered.push((id, unsafe { CStr::from_ptr(name) }.to_string_lossy().into_owned()));
        }
    }
    choose(offered, std::env::var("BRAVICE_FSR_VERSION").is_ok_and(|v| v.trim() == "3"))
}

/// The patch number of an FSR 3.1 version (`3.1.5` → 5); `None` for any other.
fn fsr_3_1_patch(name: &str) -> Option<u32> {
    let patch = name.strip_prefix("3.1.")?;
    let digits = patch.len() - patch.trim_start_matches(|c: char| c.is_ascii_digit()).len();
    patch[..digits].parse().ok()
}

/// Of the versions offered: the newest FSR 4 unless `want_3`, else the newest FSR 3.1.
fn choose(offered: Vec<(u64, String)>, want_3: bool) -> Result<(u64, String), String> {
    tracing::info!(offered = ?offered.iter().map(|(_, n)| n.as_str()).collect::<Vec<_>>(), want_3, "FidelityFX: upscalers offered for this card");
    if !want_3 && let Some(at) = offered.iter().enumerate().filter(|(_, (_, n))| is_fsr_4(n)).max_by(|a, b| a.1.1.cmp(&b.1.1)).map(|(at, _)| at) {
        return Ok(offered.into_iter().nth(at).expect("found above"));
    }
    let newest = offered.iter().enumerate().filter_map(|(at, (_, n))| fsr_3_1_patch(n).map(|p| (p, at))).max_by_key(|&(p, _)| p);
    match newest {
        Some((_, at)) => Ok(offered.into_iter().nth(at).expect("found above")),
        None => Err(format!(
            "it offers this card neither FSR 4 nor FSR 3.1 (offered: {})",
            if offered.is_empty() { "nothing".to_owned() } else { offered.iter().map(|(_, n)| n.as_str()).collect::<Vec<_>>().join(", ") }
        )),
    }
}

/// The host backend after the title's upscaler description, in place of the console's backend
/// that follows it; anywhere else the console's is left for the PC build to pass over.
fn link(upscale: &mut CreateUpscale, backend: &mut Backend) {
    let after = upscale.header.next;
    // SAFETY: the title's chain.
    backend.header.next = match unsafe { after.as_ref() } {
        Some(h) if h.kind == CONSOLE_BACKEND => h.next,
        _ => after,
    };
    backend.header.kind = HOST_BACKEND;
    upscale.header.next = &raw mut backend.header;
}

/// A FidelityFX resource state as the host state it means; `None` for generic read and
/// indirect arguments, which a host texture cannot be in.
fn host_state(state: u32) -> Option<u32> {
    Some(match state {
        0x1 | 0x80 => 0,
        0x2 => 0x8,
        0x4 => 0x40,
        0x8 => 0x80,
        0xc => 0xc0,
        0x10 => 0x800,
        0x20 => 0x400,
        0x100 => 0x4,
        0x200 => 0x10,
        _ => return None,
    })
}

fn fits(extent: [u32; 2], maximum: [u32; 2]) -> bool {
    extent[0] != 0 && extent[1] != 0 && extent[0] <= maximum[0] && extent[1] <= maximum[1]
}

fn dispatch_output(render: [u32; 2], output: [u32; 2], max_render: [u32; 2], max_output: [u32; 2]) -> Option<[u32; 2]> {
    let output = if output == [0, 0] { max_output } else { output };
    (fits(render, max_render) && fits(output, max_output) && fits(render, output)).then_some(output)
}

fn minimum_extent(index: usize, flags: u32, render: [u32; 2], output: [u32; 2]) -> [u32; 2] {
    match index {
        6 => output,
        2 if flags & DISPLAY_RESOLUTION_MOTION_VECTORS != 0 => output,
        3 => [1, 1],
        _ => render,
    }
}

/// `ffxCreateContext` of the title.
///
/// # Safety
/// The title's arguments: a context slot, a chain of descriptions, its allocator.
pub unsafe fn create(context: *mut *mut c_void, desc: *mut c_void, memory: *const c_void) -> u32 {
    let Some(host) = HOST.get() else { return NO_PROVIDER };
    let desc = desc.cast::<Header>();
    if context.is_null() || desc.is_null() {
        return PARAMETER;
    }
    // SAFETY: the title's chain.
    let kind = unsafe { (*desc).kind };
    if kind != CREATE_UPSCALE {
        once!(warn, kind = format_args!("{kind:#x}"), "FidelityFX for PC: only the upscaler runs on the host; another effect was refused");
        return NO_PROVIDER;
    }
    // SAFETY: an upscaler description, by its type.
    let mut upscale = Box::new(unsafe { desc.cast::<CreateUpscale>().read() });
    let mut backend = Box::new(Backend { header: Header { kind: HOST_BACKEND, next: null_mut() }, device: host.device.as_raw() });
    link(&mut upscale, &mut backend);
    let mut requested = Box::new(OverrideVersion { header: Header { kind: OVERRIDE_VERSION, next: backend.header.next }, id: host.provider_id });
    backend.header.next = &raw mut requested.header;
    // SAFETY: a PC chain; the title's later descriptions live for the call.
    let code = unsafe { (host.create)(context, &mut upscale.header, memory) };
    if code != OK {
        tracing::error!(code, render = ?upscale.max_render, output = ?upscale.max_output, flags = format_args!("{:#x}", upscale.flags), "FidelityFX for PC: the host refused the title's upscaler");
        return code;
    }
    let mut version = ProviderVersion { header: Header { kind: GET_PROVIDER_VERSION, next: null_mut() }, id: 0, name: null() };
    // SAFETY: a provider query of the context just made.
    let query_code = unsafe { (host.query)(context, &mut version.header) };
    // SAFETY: a NUL-terminated name the DLL keeps, if any.
    let name = (!version.name.is_null()).then(|| unsafe { CStr::from_ptr(version.name) }.to_string_lossy().into_owned());
    if query_code != OK || version.id != host.provider_id {
        tracing::warn!(query_code, provider = name.as_deref().unwrap_or("?"), requested = host.provider_name, "FidelityFX for PC: another provider than the one asked for was made");
        // SAFETY: the PC build made it with this allocator.
        unsafe { (host.destroy)(context, memory) };
        return NO_PROVIDER;
    }
    tracing::info!(provider = name.as_deref().unwrap_or("?"), render = ?upscale.max_render, output = ?upscale.max_output, flags = format_args!("{:#x}", upscale.flags), "FidelityFX for PC: upscaler context on the host");
    // SAFETY: a successful creation wrote the context into the slot.
    let handle = unsafe { *context } as usize;
    let made = Arc::new(Context {
        live: Mutex::new(true),
        first_dispatch: std::sync::Once::new(),
        creation: CreateChain { description: upscale, _backend: backend, _version: requested },
    });
    CONTEXTS.lock().unwrap_or_else(|e| e.into_inner()).insert(handle, made);
    OK
}

/// `ffxDestroyContext` of the title, once what it submitted has run.
///
/// # Safety
/// The title's arguments.
pub unsafe fn destroy(context: *mut *mut c_void, memory: *const c_void) -> u32 {
    let Some(host) = HOST.get() else { return NO_PROVIDER };
    if context.is_null() {
        return PARAMETER;
    }
    // SAFETY: the title's context slot.
    let handle = unsafe { *context } as usize;
    let Some(ctx) = CONTEXTS.lock().unwrap_or_else(|e| e.into_inner()).get(&handle).cloned() else { return PARAMETER };
    let mut live = ctx.live.lock().unwrap_or_else(|e| e.into_inner());
    if !*live {
        return PARAMETER;
    }
    // Lists the title submitted may still record or run its upscalings.
    crate::external::finish_submitted();
    // SAFETY: a live context of the PC build's.
    let code = unsafe { (host.destroy)(context, memory) };
    if code == OK {
        *live = false;
        let mut contexts = CONTEXTS.lock().unwrap_or_else(|e| e.into_inner());
        if contexts.get(&handle).is_some_and(|c| Arc::ptr_eq(c, &ctx)) {
            contexts.remove(&handle);
        }
    }
    code
}

/// `ffxConfigure` of the title: settings name nothing console-specific.
///
/// # Safety
/// The title's arguments.
pub unsafe fn configure(context: *mut *mut c_void, desc: *mut c_void) -> u32 {
    // SAFETY: the title's arguments.
    HOST.get().map_or(NO_PROVIDER, |h| unsafe { (h.configure)(context, desc.cast()) })
}

/// `ffxQuery` of the title, with the host device where it names the console's.
///
/// # Safety
/// The title's arguments.
pub unsafe fn query(context: *mut *mut c_void, desc: *mut c_void) -> u32 {
    let Some(host) = HOST.get() else { return NO_PROVIDER };
    let desc = desc.cast::<Header>();
    if desc.is_null() {
        return PARAMETER;
    }
    // SAFETY: the title's description, by its type; its out pointers are kept.
    unsafe {
        match (*desc).kind {
            GET_VERSIONS => {
                let mut q = *desc.cast::<GetVersions>();
                q.device = host.device.as_raw();
                (host.query)(context, &mut q.header)
            }
            MEMORY_USAGE_WITH_DEVICE => {
                let mut q = *desc.cast::<MemoryUsageWithDevice>();
                q.device = host.device.as_raw();
                (host.query)(context, &mut q.header)
            }
            _ => (host.query)(context, desc),
        }
    }
}

/// `ffxDispatch` of the title: an upscaling, recorded at its place of the title's list on the
/// host, and noted for frame generation. `up` is the same upscaling in our terms.
///
/// # Safety
/// The title's arguments.
pub unsafe fn dispatch(context: *mut *mut c_void, desc: *mut c_void, up: &Upscale) -> u32 {
    if HOST.get().is_none() {
        return NO_PROVIDER;
    }
    let desc = desc.cast::<Header>();
    if context.is_null() || desc.is_null() {
        return PARAMETER;
    }
    // SAFETY: the title's description and context slot.
    let (kind, handle) = unsafe { ((*desc).kind, *context as usize) };
    if kind != DISPATCH_UPSCALE {
        once!(warn, kind = format_args!("{kind:#x}"), "FidelityFX for PC: only upscaling runs on the host; a dispatch was refused");
        return UNKNOWN_TYPE;
    }
    // SAFETY: an upscaling, by its type; copied, as the recording comes later.
    let dispatch = unsafe { desc.cast::<DispatchUpscale>().read() };
    if let Some(index) = [0, 1, 2, 6].into_iter().find(|&i| dispatch.resources[i].resource.is_null()) {
        once!(warn, index, "FidelityFX for PC: a dispatch is missing a required texture");
        return PARAMETER;
    }
    let Some(ctx) = CONTEXTS.lock().unwrap_or_else(|e| e.into_inner()).get(&handle).cloned() else {
        once!(warn, "FidelityFX for PC: a dispatch on a context the host did not make");
        return PARAMETER;
    };
    let create = &ctx.creation.description;
    let Some(output) = dispatch_output(dispatch.render_size, dispatch.upscale_size, create.max_render, create.max_output) else {
        once!(warn, render = ?dispatch.render_size, output = ?dispatch.upscale_size, max_render = ?create.max_render, max_output = ?create.max_output, "FidelityFX for PC: a dispatch's sizes are outside its context's");
        return PARAMETER;
    };
    let framegen = super::fsr::noting();
    let id = super::NEXT_ID.fetch_add(1, Relaxed) + 1;
    let up = *up;
    let work = SendDispatch(dispatch);
    let asked = crate::list::external(
        up.list,
        Box::new(move |host_list| {
            let work = work;
            let recorded = record(host_list, handle, &ctx, work.0, output);
            if recorded && framegen {
                super::note(host_list, &up, id);
            }
            recorded
        }),
    );
    if !asked {
        once!(warn, "FidelityFX for PC: the title's list records nowhere (no host list); no upscaling");
        return PARAMETER;
    }
    UPSCALED.fetch_add(1, Relaxed);
    OK
}

/// Upscalings recorded on the host since the start.
pub static UPSCALED: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);

/// A dispatch description sent to the thread that records it.
#[derive(Clone, Copy)]
struct SendDispatch(DispatchUpscale);
// SAFETY: pointers to title objects that live until the list has run, and the list's own.
unsafe impl Send for SendDispatch {}

/// Records the upscaling on `host_list`: the title's textures as their host copies in the
/// states given, the host list for the console's. Whether it was recorded.
fn record(host_list: &crate::host::HostList, handle: usize, ctx: &Context, mut dispatch: DispatchUpscale, output: [u32; 2]) -> bool {
    let Some(host) = HOST.get() else { return false };
    let live = ctx.live.lock().unwrap_or_else(|e| e.into_inner());
    if !*live {
        return false;
    }
    let title_output = dispatch.resources[6].resource.cast::<Object>().cast_const();
    let flags = ctx.creation.description.flags;
    // Alive for the call (the list holds them too).
    let mut textures = Vec::new();
    for (index, r) in dispatch.resources.iter_mut().enumerate() {
        if r.resource.is_null() {
            continue;
        }
        let resource = r.resource.cast::<Object>().cast_const();
        if index < 6 && crate::external::prepare_input(host_list, resource).is_none() {
            once!(warn, index, "FidelityFX for PC: an input could not be prepared; no upscaling");
            return false;
        }
        let wanted = host_state(r.state);
        let Some((texture, _)) = wanted.and_then(|w| crate::external::host_texture(host_list, resource, w).filter(|&(_, s)| s == w)) else {
            once!(warn, index, state = r.state, "FidelityFX for PC: a texture has no host copy in its state; no upscaling");
            return false;
        };
        // SAFETY: a live texture.
        let desc = unsafe { texture.GetDesc() };
        let needed = minimum_extent(index, flags, dispatch.render_size, output);
        if desc.Width < u64::from(needed[0]) || desc.Height < needed[1] {
            once!(warn, index, ?needed, width = desc.Width, height = desc.Height, "FidelityFX for PC: a texture is smaller than the dispatch; no upscaling");
            return false;
        }
        r.resource = texture.as_raw();
        textures.push(texture);
    }
    dispatch.list = host_list.list.as_raw();
    let mut slot = handle as *mut c_void;
    // SAFETY: the PC dispatch on host objects; the context is live and held.
    let code = unsafe { (host.dispatch)(&mut slot, &raw mut dispatch.header) };
    if code != OK {
        once!(warn, code, "FidelityFX for PC: the host refused the title's upscaling");
        return false;
    }
    crate::external::output_written(title_output);
    ctx.first_dispatch.call_once(|| {
        tracing::info!(render = ?dispatch.render_size, output = ?output, jitter = ?dispatch.jitter, motion_vector_scale = ?dispatch.motion_scale, "FidelityFX for PC: the title's first upscaling on the host");
    });
    true
}

#[cfg(test)]
mod tests {
    use super::*;

    /// FSR 4 where it is offered, unless 3 is asked; else the newest 3.1; else an error.
    #[test]
    fn the_newest_fsr_4_else_the_newest_3_1_is_chosen() {
        let v = |list: &[&str]| list.iter().enumerate().map(|(i, n)| (i as u64, (*n).to_owned())).collect::<Vec<_>>();
        assert_eq!(choose(v(&["3.1.4", "4.1.2", "3.1.5"]), false).unwrap().1, "4.1.2");
        assert_eq!(choose(v(&["3.1.4", "4.1.2", "3.1.5"]), true).unwrap().1, "3.1.5");
        assert_eq!(choose(v(&["3.1.4", "3.1.10"]), false).unwrap().1, "3.1.10");
        assert!(choose(v(&["2.3.4"]), false).is_err());
        assert!(choose(Vec::new(), false).is_err());
    }

    /// Only the console's backend after the upscaler is replaced; the rest of the chain stays.
    #[test]
    fn the_host_backend_replaces_the_consoles() {
        let mut tail = Header { kind: 0x99, next: null_mut() };
        let mut console = Header { kind: CONSOLE_BACKEND, next: &raw mut tail };
        let mut up = CreateUpscale { header: Header { kind: CREATE_UPSCALE, next: &raw mut console }, flags: 0, max_render: [1; 2], max_output: [1; 2], message: 0 };
        let mut backend = Backend { header: Header { kind: 0, next: null_mut() }, device: null_mut() };
        link(&mut up, &mut backend);
        assert_eq!(backend.header.kind, HOST_BACKEND);
        assert_eq!(up.header.next, &raw mut backend.header);
        assert_eq!(backend.header.next, &raw mut tail);
    }

    /// A dispatch's output is its context's largest when it names none, and fits.
    #[test]
    fn dispatch_sizes_fit_their_context() {
        assert_eq!(dispatch_output([1280, 720], [0, 0], [1280, 720], [1920, 1080]), Some([1920, 1080]));
        assert_eq!(dispatch_output([1280, 720], [2560, 1440], [1280, 720], [1920, 1080]), None);
        assert_eq!(dispatch_output([0, 720], [1920, 1080], [1280, 720], [1920, 1080]), None);
    }
}
