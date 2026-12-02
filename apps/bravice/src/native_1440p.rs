//! A selectable SDR output mode for the supported retail image (game build
//! 1.0.2.1). The requested output size, scanout reservation, temporal scene
//! scale and Settings viewport load are patched before the image is mapped.
//! The scene is native to the selected output unless an upscaler is enabled,
//! or the legacy 1080p-to-output mode is selected.
//!
//! Ported from DexNom's fork (DexNom/VIctory, `apps/bravice/src/native_1440p.rs`,
//! GPL-3.0-or-later). Every field is checked
//! against the stock bytes first: another build is refused, not patched.

use anyhow::{Context, Result, ensure};
use bravice_formats::texture::{Dimension, Swizzle, Texture, TextureDesc};
use bravice_hle::streamline::Mode;
use bravice_loader::PreparedImage;

/// Whether `bytes` are the stock ones whose BLAKE3 hash (hex) is `hash`.
/// The stock bytes of each place patched are kept as their hash only: no
/// bytes of the title are in this repository.
fn same(bytes: &[u8], hash: &str) -> bool {
    blake3::hash(bytes).to_hex().as_str() == hash
}

pub(super) const RETAIL_BUILD: &str = "b99f876b74d4a77f03af5f878223b27bd647b5c35a79d5decd9f716504239e93";
pub(super) const WIDTH: u32 = 2560;
pub(super) const HEIGHT: u32 = 1440;

/// The selected output size. Without `BRAVICE_OUTPUT_RESOLUTION`, the historical
/// default remains 2560x1440 (or 1920x1080 with `BRAVICE_OUTPUT_1080P=1`).
/// A prior 8 GB GPU test already ran out of VRAM at 1440p with frame generation,
/// so larger outputs are available as choices, not promises of playable performance.
pub(super) fn size() -> (u32, u32) {
    if let Ok(value) = std::env::var("BRAVICE_OUTPUT_RESOLUTION")
        && let Some((w, h)) = value.split_once('x')
        && let (Ok(w), Ok(h)) = (w.parse::<u32>(), h.parse::<u32>())
        && matches!((w, h),
            (640, 480) | (720, 480) | (720, 576) | (1280, 720) | (1600, 900) |
            (1920, 1080) | (2560, 1440) | (3840, 2160))
    {
        return (w, h);
    }
    if std::env::var("BRAVICE_OUTPUT_1080P").as_deref() == Ok("1") { (1920, 1080) } else { (WIDTH, HEIGHT) }
}
const SDR_MODE: u32 = 0x0615_c100;
const STOCK_SDR_MODE: &str = "abfb5438d8153b6a0b8d08f33f4f0066e5383925b55aacc5f669131f3f51d4cf";
const SCANOUT_RESERVATION: u32 = 0x0247_ad4a;
const TEMPORAL_SCALE: u32 = 0x028f_1e7e;
const UI_VIEWPORT_LOAD: u32 = 0x0580_48d4;

/// The render target size as a fraction of the selected output. Series S keeps
/// its 1280x720 scene when output is larger; the other profiles use the output
/// itself unless the legacy 1080p scene cap was requested.
/// Optional internal scene size, independent of the SDR output size.
/// The title's temporal renderer uses one uniform scale, so custom dimensions
/// must preserve the output aspect ratio. Values are validated before patching.
fn custom_scene_size() -> Result<Option<(u32, u32)>> {
    let Ok(value) = std::env::var("BRAVICE_RENDER_RESOLUTION") else {
        return Ok(None);
    };
    let (w, h) = value.split_once('x').context("BRAVICE_RENDER_RESOLUTION must be WIDTHxHEIGHT")?;
    let (w, h) = (w.parse::<u32>().context("invalid render width")?, h.parse::<u32>().context("invalid render height")?);
    ensure!(
        (320..=3840).contains(&w) && (240..=2160).contains(&h) && w % 8 == 0 && h % 8 == 0,
        "custom render resolution must be at least 320x240, at most 3840x2160, and both dimensions must be multiples of 8"
    );
    Ok(Some((w, h)))
}

fn scene_scale(out_w: u32, out_h: u32, render_1080p: bool, series_s: bool) -> f32 {
    let (limit_w, limit_h) = if render_1080p {
        (1920, 1080)
    } else if series_s {
        (1280, 720)
    } else {
        (out_w, out_h)
    };
    (limit_w.min(out_w) as f32 / out_w as f32)
        .min(limit_h.min(out_h) as f32 / out_h as f32)
}

/// Converts a requested custom scene size into the single uniform scale used by
/// the title's FidelityFX renderer. Both dimensions must be exactly representable.
fn custom_scene_scale(output: [u32; 2], custom: Option<(u32, u32)>) -> Result<Option<(f32, [u32; 2])>> {
    let Some((width, height)) = custom else { return Ok(None) };
    let [out_w, out_h] = output;
    ensure!(width <= out_w && height <= out_h,
        "custom render resolution {width}x{height} must fit within output {out_w}x{out_h}");
    let scale = (width as f32 / out_w as f32).min(height as f32 / out_h as f32);
    let actual = [(out_w as f32 * scale).round() as u32, (out_h as f32 * scale).round() as u32];
    ensure!(actual == [width, height],
        "custom render resolution {width}x{height} cannot be represented by the title's uniform scale at output {out_w}x{out_h}; choose the same aspect ratio");
    Ok(Some((scale, actual)))
}

/// Patches `image` for the selected output size. Series S keeps its 1280x720
/// native scene when no upscaler is active; Series X draws at the output size.
/// The legacy `render_1080p` mode caps the scene at 1920x1080.
pub(super) fn prepare(image: &mut PreparedImage, render_1080p: bool, series_s: bool) -> Result<(u32, u32)> {
    ensure!(
        image.original_hash.to_hex().as_str() == RETAIL_BUILD,
        "custom output resolutions are only known for the retail build {RETAIL_BUILD}"
    );

    // The selected output dimensions (`size`).
    let (out_w, out_h) = size();
    let mode = field::<16>(image, SDR_MODE)?;
    ensure!(same(&mode[..], STOCK_SDR_MODE), "unexpected Series X SDR mode");
    mode[..4].copy_from_slice(&out_w.to_le_bytes());
    mode[4..8].copy_from_slice(&out_h.to_le_bytes());

    // Two 64 KiB-aligned, tiled RGBA8 scanout buffers. The reservation is
    // rounded to 2 MiB, matching the title's allocation check.
    let texture = Texture::new(&TextureDesc {
        dimension: Dimension::Tex2d,
        width: out_w,
        height: out_h,
        depth_or_array: 1,
        mips: 1,
        format: 28,
        samples: 1,
        swizzle: Swizzle::SW_64KB_D_X,
    })
    .map_err(|error| anyhow::anyhow!("output scanout layout: {error:?}"))?;
    let pool_size =
        u32::try_from((texture.size.next_multiple_of(64 * 1024) * 2).next_multiple_of(2 << 20))?;
    let reservation = field::<5>(image, SCANOUT_RESERVATION)?;
    ensure!(*reservation == [0xb9, 0, 0, 0, 4], "unexpected Series X scanout reservation");
    reservation[1..].copy_from_slice(&pool_size.to_le_bytes());

    let scale = field::<4>(image, TEMPORAL_SCALE)?;
    ensure!(*scale == (2.0f32 / 3.0).to_le_bytes(), "unexpected retail temporal scene scale");
    // Arbitrary scene dimensions are applied in the FidelityFX renderer below,
    // where the title computes its actual render-target dimensions from the scale.
    let render_scale = scene_scale(out_w, out_h, render_1080p, series_s);
    let render_width = (out_w as f32 * render_scale).round().max(1.0) as u32;
    let render_height = (out_h as f32 * render_scale).round().max(1.0) as u32;
    *scale = render_scale.to_le_bytes();

    // Settings lays out its preview panels with a viewport setter of its
    // own that loads the legacy UI size (3840x2160) even when a smaller or
    // larger output surface was made: it reads the selected SDR mode instead.
    let viewport = field::<8>(image, UI_VIEWPORT_LOAD)?;
    ensure!(
        *viewport == [0xc5, 0xfb, 0x10, 0x0d, 0x10, 0xf0, 0x13, 0x05],
        "unexpected Settings viewport size load"
    );
    let displacement = (SDR_MODE as i32) - (UI_VIEWPORT_LOAD as i32 + 8);
    viewport[4..].copy_from_slice(&displacement.to_le_bytes());
    Ok((render_width, render_height))
}

/// The title's renderer selection: `mov eax, 6; cmovne eax, ecx` (the
/// title's own temporal pass, or on Series S with the upscaler there the
/// FidelityFX path, 7).
const RENDERER_SELECTION: u32 = 0x007e_9421;
const STOCK_RENDERER_SELECTION: &str = "f0633abf37df17124108b1e37be64645bd4b2412b0524c2f89334f22bd948464";
/// The FidelityFX path's render size: the console check's result (Series S)
/// is noted as the FidelityFX quality mode and picks the scaled branch
/// (`movzx eax, al; mov [r14+0x90], eax; test al, al; jne`), whose scale
/// multiplies the output size.
const UPSCALER_SIZING: u32 = 0x028e_f69a;
const STOCK_UPSCALER_SIZING: &str = "2ae2ac102d12ca003cb218413ef018e4dba68fc2003654a30c1743e13a820ffd";
/// The native branch's load of 1.0, and the scaled branch's of the scale.
const NATIVE_LOAD: u32 = 0x028e_f6a8;
const STOCK_NATIVE_LOAD: &str = "2579c24601d173b086a8136edf54ffd82720e6bf186f9139274bb09a45ddadf5";
const SCALED_LOAD: u32 = 0x028e_f6b2;
const STOCK_SCALED_LOAD: &str = "e218882c95d2e16163a409d55b3451519414eb87c4d6220785dc09852d4e14f4";
/// The scale the scaled branch loads (shared with other code: not written).
const UPSCALER_SCALE: u32 = 0x0615_d95c;

/// Makes the title render through its FidelityFX upscaler path (renderer 7,
/// as Series S does) so DLSS can take over its upscale dispatches
/// (`bravice_hle::modules::fidelityfx`). Series X keeps the title's own
/// temporal pass when no upscaler is active. The FFX mode remains `mode`'s;
/// Series S scales its fixed internal scene height to the selected output,
/// while Series X keeps the exact DLSS ratio. Every patched instruction is
/// checked against the stock bytes first; nothing is written if one differs.
///
/// From DexNom's fork (DexNom/VIctory, `apps/bravice/src/native_1440p.rs`,
/// `prepare_fsr_4k`, GPL-3.0-or-later), there for a 4K output; kept here
/// with the selected-output one.
pub(super) fn prepare_upscaler(image: &mut PreparedImage, mode: Mode, series_s: bool) -> Result<[u32; 2]> {
    ensure!(
        image.original_hash.to_hex().as_str() == RETAIL_BUILD,
        "the upscaler path is only known for the retail build {RETAIL_BUILD}"
    );
    ensure!(same(&field::<8>(image, RENDERER_SELECTION)?[..], STOCK_RENDERER_SELECTION), "unexpected renderer selection");
    ensure!(same(&field::<14>(image, UPSCALER_SIZING)?[..], STOCK_UPSCALER_SIZING), "unexpected upscaler render size selection");
    ensure!(same(&field::<10>(image, NATIVE_LOAD)?[..], STOCK_NATIVE_LOAD), "unexpected upscaler native scale load");
    ensure!(same(&field::<8>(image, SCALED_LOAD)?[..], STOCK_SCALED_LOAD), "unexpected upscaler scaled load");
    ensure!(*field::<4>(image, UPSCALER_SCALE)? == (2.0f32 / 3.0).to_le_bytes(), "unexpected upscaler scale");
    let temporal = f32::from_le_bytes(*field::<4>(image, TEMPORAL_SCALE)?);
    ensure!(
        temporal.is_finite() && (0.0..=1.0).contains(&temporal) && temporal > 0.0,
        "unexpected temporal scene scale {temporal}"
    );
    // Renderer 7 every time it is asked (the console check has run).
    *field::<8>(image, RENDERER_SELECTION)? = [0xb8, 7, 0, 0, 0, 0x90, 0x90, 0x90];
    // `mov eax, mode; mov [r14+0x90], eax; jmp scaled`.
    *field::<14>(image, UPSCALER_SIZING)? = [0xb8, mode.ffx_mode(), 0, 0, 0, 0x41, 0x89, 0x86, 0x90, 0, 0, 0, 0xeb, 0x0a];
    let (out_w, out_h) = size();
    let output = [out_w, out_h];
    let custom = custom_scene_scale(output, custom_scene_size()?)?;
    let (scale, render) = if let Some((scale, render)) = custom {
        (scale, render)
    } else {
        let render = if series_s { mode.render_size_series_s(output) } else { mode.render_size(output) };
        // Preserve the exact DLSS ratio on Series X; Series S uses its fixed
        // scene-height target, expressed as a fraction of the chosen output.
        let scale = if series_s { render[1] as f32 / out_h as f32 } else { mode.scale() };
        (scale, render)
    };
    if scale != 2.0 / 3.0 {
        // The jump leaves the native branch unreached: its load's operand
        // becomes a literal of ours, which the scaled branch loads.
        let literal = NATIVE_LOAD + 4;
        *field::<4>(image, literal)? = scale.to_le_bytes();
        let displacement = literal as i32 - (SCALED_LOAD as i32 + 8);
        *field::<4>(image, SCALED_LOAD + 4)? = displacement.to_le_bytes();
    }
    *field::<4>(image, TEMPORAL_SCALE)? = scale.to_le_bytes();
    Ok(render)
}

fn field<const N: usize>(image: &mut PreparedImage, rva: u32) -> Result<&mut [u8; N]> {
    let offset = image.info.rva_to_file_offset(rva).context("display profile field missing")? as usize;
    image
        .bytes
        .get_mut(offset..offset + N)
        .context("incomplete display profile field")?
        .try_into()
        .context("invalid display profile field length")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn custom_scene_resolution_scales_independently_of_output() {
        assert_eq!(scene_scale(2560, 1440, false, false, Some((1280, 720))), 0.5);
        assert_eq!(scene_scale(1920, 1080, false, true, Some((960, 540))), 0.5);
        assert_eq!(scene_scale(1920, 1080, false, true, None), 2.0 / 3.0);
    }

    #[test]
    fn custom_scene_resolution_uses_the_fidelityfx_scale() {
        assert_eq!(custom_scene_scale([2560, 1440], Some((640, 360))).unwrap(), Some((0.25, [640, 360])));
        assert_eq!(custom_scene_scale([1920, 1080], Some((1280, 720))).unwrap(), Some((2.0 / 3.0, [1280, 720])));
        assert!(custom_scene_scale([1920, 1080], Some((1280, 800))).is_err());
        assert!(custom_scene_scale([1280, 720], Some((1920, 1080))).is_err());
    }

    #[test]
    fn series_s_keeps_its_native_scene_when_output_is_larger() {
        assert_eq!((scene_scale(1920, 1080, false, true, None) * 1920.0).round() as u32, 1280);
        assert_eq!((scene_scale(3840, 2160, false, true, None) * 3840.0).round() as u32, 1280);
        assert_eq!((scene_scale(7680, 4320, false, true, None) * 7680.0).round() as u32, 1280);
        assert_eq!((scene_scale(7680, 4320, false, true) * 4320.0).round() as u32, 720);
        assert_eq!(scene_scale(2560, 1440, false, false, None), 1.0);
        assert_eq!(scene_scale(2560, 1440, true, false, None), 0.75);
    }

    #[test]
    fn series_s_upscaler_modes_keep_their_scene_height_at_any_output_size() {
        let output = [7680, 4320];
        for (mode, expected) in [
            (Mode::Dlaa, [1920, 1080]),
            (Mode::Quality, [1280, 720]),
            (Mode::Balanced, [1113, 626]),
            (Mode::Performance, [960, 540]),
        ] {
            assert_eq!(mode.render_size_series_s(output), expected, "{}", mode.name());
        }
        assert_eq!(Mode::Quality.render_size_series_s([1280, 720]), [1280, 720]);
    }

    /// With the retail executable named by `BRAVICE_DISPLAY_PROFILE_TEST_IMAGE`
    /// (not part of the repository): the display, scanout, temporal scale
    /// and viewport fields hold the selected output's values.
    #[test]
    fn patches_the_retail_image_for_selected_output() {
        let Some(path) = std::env::var_os("BRAVICE_DISPLAY_PROFILE_TEST_IMAGE") else {
            return;
        };
        let bytes = std::fs::read(path).unwrap();
        for (render_1080p, scene) in [(false, (2560, 1440)), (true, (1920, 1080))] {
            let mut image = bravice_loader::prepare(&bytes).unwrap();
            assert_eq!(prepare(&mut image, render_1080p, false).unwrap(), scene);
            let mode = *field::<16>(&mut image, SDR_MODE).unwrap();
            assert_eq!(mode[..4], WIDTH.to_le_bytes());
            assert_eq!(mode[4..8], HEIGHT.to_le_bytes());
            let scale = f32::from_le_bytes(*field::<4>(&mut image, TEMPORAL_SCALE).unwrap());
            assert_eq!((WIDTH as f32 * scale) as u32, scene.0);
            let load = *field::<8>(&mut image, UI_VIEWPORT_LOAD).unwrap();
            let disp = i32::from_le_bytes(load[4..].try_into().unwrap());
            assert_eq!(UI_VIEWPORT_LOAD.wrapping_add(8).wrapping_add_signed(disp), SDR_MODE);
            // Patched once, the image is no longer the stock one: refused.
            assert!(prepare(&mut image, render_1080p, false).is_err());
        }
    }

    /// With the retail executable (as above): the upscaler path at each
    /// mode, alone (stock output) and after the selected-output patch; the
    /// scaled branch then loads the selected render scale and the noted mode
    /// remains its FidelityFX mode.
    #[test]
    fn patches_the_upscaler_path() {
        let Some(path) = std::env::var_os("BRAVICE_DISPLAY_PROFILE_TEST_IMAGE") else {
            return;
        };
        let bytes = std::fs::read(path).unwrap();
        for native in [false, true] {
            for mode in [Mode::Dlaa, Mode::Quality, Mode::Balanced, Mode::Performance, Mode::UltraPerformance] {
                let mut image = bravice_loader::prepare(&bytes).unwrap();
                if native {
                    prepare(&mut image, false, false).unwrap();
                }
                prepare_upscaler(&mut image, mode, false).unwrap();
                assert_eq!(*field::<8>(&mut image, RENDERER_SELECTION).unwrap(), [0xb8, 7, 0, 0, 0, 0x90, 0x90, 0x90]);
                let sizing = *field::<14>(&mut image, UPSCALER_SIZING).unwrap();
                assert_eq!(sizing[1], mode.ffx_mode());
                assert_eq!(sizing[12..], [0xeb, 0x0a]);
                // The jump lands on the scaled load.
                assert_eq!(UPSCALER_SIZING + 14 + 0x0a, SCALED_LOAD);
                let disp = i32::from_le_bytes(*field::<4>(&mut image, SCALED_LOAD + 4).unwrap());
                let loaded = (SCALED_LOAD + 8).wrapping_add_signed(disp);
                assert_eq!(f32::from_le_bytes(*field::<4>(&mut image, loaded).unwrap()), mode.scale());
                assert_eq!(f32::from_le_bytes(*field::<4>(&mut image, TEMPORAL_SCALE).unwrap()), mode.scale());
                // The shared constant stays as it was.
                assert_eq!(*field::<4>(&mut image, UPSCALER_SCALE).unwrap(), (2.0f32 / 3.0).to_le_bytes());
                // Patched once, refused.
                assert!(prepare_upscaler(&mut image, mode, false).is_err());
            }
        }
    }
}
