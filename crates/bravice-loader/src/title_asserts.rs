//! Debug assertions left in the title that end a run on a PC, made `nop`s at load (from
//! eikkapine/victory-amd ecd57c1). Each site's bytes are compared first: another build of the
//! title is left alone.

use crate::patch_code::{Patched, matches, write_code};

/// A site: where, what it is, and the bytes expected there.
struct Site {
    at: usize,
    what: &'static str,
    bytes: &'static [u8],
    /// The byte (in `bytes`) that becomes a `nop`.
    int3: usize,
}

/// `int3` between a `jmp` back and a `jmp` to the function's common exit (+0x4dcbc9d): on PC
/// it fired in play (RX 7600, Windows 10: 0x80000003 at image+0x4dcbc9d, every time) and ended
/// the run. A `nop`, it falls through to that exit.
const ASSERT_EXIT: Site = Site {
    at: 0x4dcbc97,
    what: "debug assertion (int3) before the common exit",
    // mov eax,[rsp+2Ch] ; jmp back ; int3 ; jmp exit
    bytes: &[0x8b, 0x44, 0x24, 0x2c, 0xeb, 0xe3, 0xcc, 0xeb, 0xea],
    int3: 6,
};

/// Applies every site; a line each in the log. `BRAVICE_TITLE_ASSERTS=1` leaves them.
///
/// # Safety
/// The image of `size` bytes at `base` is mapped and nothing of it runs yet.
#[cfg(windows)]
pub unsafe fn apply(base: usize, size: usize) {
    if std::env::var_os("BRAVICE_TITLE_ASSERTS").is_some_and(|v| v == "1") {
        return;
    }
    for site in &[ASSERT_EXIT][..] {
        // SAFETY: the caller's promise.
        let done = match unsafe { matches(base, size, site.at, site.bytes) } {
            Ok(true) => {
                let mut code = site.bytes.to_vec();
                code[site.int3] = 0x90;
                // SAFETY: inside the image (compared above), no thread runs it yet.
                match unsafe { write_code(base + site.at, &code) } {
                    Ok(()) => Patched::Done,
                    Err(why) => Patched::Failed(why),
                }
            }
            Ok(false) => Patched::Differs,
            Err(why) => Patched::Failed(why),
        };
        tracing::info!(site = format_args!("{:#x}", site.at + site.int3), what = site.what, ?done, "title assertion made a nop");
    }
}

#[cfg(test)]
mod tests {
    #[test]
    fn the_int3_is_where_the_site_says() {
        let site = super::ASSERT_EXIT;
        assert_eq!(site.bytes[site.int3], 0xcc);
        assert_eq!(site.at + site.int3, 0x4dcbc9d);
    }
}
