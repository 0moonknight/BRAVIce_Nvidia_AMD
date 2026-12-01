//! Small helpers the cheats use (test_Matport, from ReVIctory's `title_settings`,
//! GPL-3.0-or-later): reading title memory safely, the thread's id.

/// Up to eight bytes at `address`, read through the kernel (`None` where nothing is there).
pub(crate) fn peek(address: usize, n: usize) -> Option<u64> {
    use windows_sys::Win32::System::Diagnostics::Debug::ReadProcessMemory;
    use windows_sys::Win32::System::Threading::GetCurrentProcess;
    if n > 8 || address == 0 {
        return None;
    }
    let mut value = [0u8; 8];
    // SAFETY: the kernel copies at most eight bytes into `value`, and fails where there is
    // nothing to read.
    let ok = unsafe { ReadProcessMemory(GetCurrentProcess(), address as *const _, value.as_mut_ptr().cast(), n, std::ptr::null_mut()) };
    (ok != 0).then(|| u64::from_le_bytes(value))
}

#[allow(dead_code)]
pub(crate) fn same_bytes(at: usize, bytes: &[u8]) -> bool {
    bytes.iter().enumerate().all(|(i, &b)| peek(at + i, 1) == Some(u64::from(b)))
}

pub(crate) fn thread_id() -> u32 {
    // SAFETY: a plain query.
    unsafe { windows_sys::Win32::System::Threading::GetCurrentThreadId() }
}
