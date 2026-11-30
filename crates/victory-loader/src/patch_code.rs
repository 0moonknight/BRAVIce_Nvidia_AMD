//! Writing small pieces of code into the title's image at load, and comparing its bytes first
//! (from ReVIctory's `constant_ring`, GPL-3.0-or-later): what the cheats' hooks
//! (`queue_hook`, `settings_hook`) patch with.

/// What became of a patch.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Patched {
    Done,
    /// The bytes are not the ones expected: left alone.
    Differs,
    Failed(&'static str),
}

/// Writes `code` at `at`.
///
/// # Safety
/// `at..at + code.len()` is mapped code no thread runs yet.
#[cfg(windows)]
pub(crate) unsafe fn write_code(at: usize, code: &[u8]) -> Result<(), &'static str> {
    use windows_sys::Win32::System::Diagnostics::Debug::FlushInstructionCache;
    use windows_sys::Win32::System::Memory::{PAGE_EXECUTE_READWRITE, VirtualProtect};
    use windows_sys::Win32::System::Threading::GetCurrentProcess;
    let mut old = 0;
    // SAFETY: as the caller says.
    unsafe {
        if VirtualProtect(at as *const _, code.len(), PAGE_EXECUTE_READWRITE, &mut old) == 0 {
            return Err("Windows would not make it writable");
        }
        std::ptr::copy_nonoverlapping(code.as_ptr(), at as *mut u8, code.len());
        VirtualProtect(at as *const _, code.len(), old, &mut old);
        FlushInstructionCache(GetCurrentProcess(), at as *const _, code.len());
    }
    Ok(())
}

/// The title's bytes at `offset` of the image, if they are `bytes`.
///
/// # Safety
/// The image of `size` bytes at `base` is mapped.
#[cfg(windows)]
pub(crate) unsafe fn matches(base: usize, size: usize, offset: usize, bytes: &[u8]) -> Result<bool, &'static str> {
    if offset.checked_add(bytes.len()).is_none_or(|end| end > size) {
        return Err("outside the image");
    }
    // SAFETY: inside the mapped image (checked above).
    Ok(unsafe { std::slice::from_raw_parts((base + offset) as *const u8, bytes.len()) } == bytes)
}
