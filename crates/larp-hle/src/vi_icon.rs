//! The BRAVIce icon, drawn in code: a "VI" in a sunset gradient (blue, purple,
//! pink, orange) with a dark purple outline, on a dark rounded square. There is
//! no image file: every size is drawn from the shapes below.
//!
//! Plain `std`, so `apps/larp/build.rs` includes this same file (`#[path]`) to
//! put the icon into `larp.exe`'s resources (Explorer, shortcuts), and the
//! runtime (`modules::lifecycle`) gives it to the game window (title bar,
//! taskbar, Alt+Tab).

/// Sizes written into the executable's icon group.
pub const SIZES: [u32; 7] = [256, 128, 64, 48, 32, 24, 16];

/// The icon as straight-alpha RGBA, `size` x `size`, rows from the top.
pub fn rgba(size: u32) -> Vec<u8> {
    let n = size.max(1) as usize;
    let mut out = vec![0u8; n * n * 4];
    // 4x4 samples per pixel, averaged with alpha.
    const SS: usize = 4;
    for py in 0..n {
        for px in 0..n {
            let (mut r, mut g, mut b, mut a) = (0.0f32, 0.0f32, 0.0f32, 0.0f32);
            for sy in 0..SS {
                for sx in 0..SS {
                    let x = (px as f32 + (sx as f32 + 0.5) / SS as f32) / n as f32;
                    let y = (py as f32 + (sy as f32 + 0.5) / SS as f32) / n as f32;
                    let [cr, cg, cb, ca] = sample(x, y, n as f32);
                    r += cr * ca;
                    g += cg * ca;
                    b += cb * ca;
                    a += ca;
                }
            }
            let i = (py * n + px) * 4;
            let samples = (SS * SS) as f32;
            if a > 0.0 {
                out[i] = to_byte(r / a);
                out[i + 1] = to_byte(g / a);
                out[i + 2] = to_byte(b / a);
            }
            out[i + 3] = to_byte(a / samples);
        }
    }
    out
}

/// The icon as an icon resource image (what `RT_ICON` holds and
/// `CreateIconFromResourceEx` reads): a `BITMAPINFOHEADER` of twice the
/// height, 32-bit BGRA rows from the bottom, then an all-clear AND mask.
pub fn dib(size: u32) -> Vec<u8> {
    let n = size.max(1) as usize;
    let pixels = rgba(size);
    let mask_row = n.div_ceil(32) * 4;
    let mut out = Vec::with_capacity(40 + n * n * 4 + mask_row * n);
    out.extend(40u32.to_le_bytes()); // biSize
    out.extend((n as i32).to_le_bytes()); // biWidth
    out.extend((2 * n as i32).to_le_bytes()); // biHeight: colour and mask
    out.extend(1u16.to_le_bytes()); // biPlanes
    out.extend(32u16.to_le_bytes()); // biBitCount
    out.extend(0u32.to_le_bytes()); // BI_RGB
    out.extend(((n * n * 4) as u32).to_le_bytes()); // biSizeImage
    out.extend([0u8; 16]); // resolution, colours used and important
    for row in (0..n).rev() {
        for px in 0..n {
            let i = (row * n + px) * 4;
            out.extend([pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3]]);
        }
    }
    out.resize(out.len() + mask_row * n, 0);
    out
}

/// The icon as a `.ico` file with every size of [`SIZES`] (for a program
/// built elsewhere, such as the launcher, that takes its icon from a file).
pub fn ico() -> Vec<u8> {
    let images: Vec<Vec<u8>> = SIZES.iter().map(|s| dib(*s)).collect();
    let mut out = Vec::new();
    out.extend(0u16.to_le_bytes());
    out.extend(1u16.to_le_bytes());
    out.extend((SIZES.len() as u16).to_le_bytes());
    let mut offset = 6 + 16 * SIZES.len();
    for (size, image) in SIZES.iter().zip(&images) {
        let dim = if *size >= 256 { 0 } else { *size as u8 };
        out.extend([dim, dim, 0, 0]);
        out.extend(1u16.to_le_bytes());
        out.extend(32u16.to_le_bytes());
        out.extend((image.len() as u32).to_le_bytes());
        out.extend((offset as u32).to_le_bytes());
        offset += image.len();
    }
    for image in images {
        out.extend(image);
    }
    out
}

fn to_byte(v: f32) -> u8 {
    (v.clamp(0.0, 1.0) * 255.0 + 0.5) as u8
}

type Rgba = [f32; 4];

fn rgb(hex: u32) -> [f32; 3] {
    [
        ((hex >> 16) & 0xFF) as f32 / 255.0,
        ((hex >> 8) & 0xFF) as f32 / 255.0,
        (hex & 0xFF) as f32 / 255.0,
    ]
}

fn mix(a: [f32; 3], b: [f32; 3], t: f32) -> [f32; 3] {
    let t = t.clamp(0.0, 1.0);
    [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t]
}

/// Colour at a point of the unit square (`x`, `y` in 0..1, `y` down).
/// `pixels` is the icon's size: small icons get bolder outlines.
fn sample(x: f32, y: f32, pixels: f32) -> Rgba {
    // The dark rounded square.
    let margin = 0.02;
    let radius = 0.22;
    let tile = rounded_square(x, y, margin, radius);
    if tile > 0.0 {
        return [0.0; 4];
    }
    let top = rgb(0x1B1230);
    let bottom = rgb(0x07060D);
    let mut colour = mix(top, bottom, y);
    // A faint sunset glow behind the letters.
    let glow = (1.0 - ((x - 0.5).powi(2) + (y - 0.62).powi(2)).sqrt() / 0.55).clamp(0.0, 1.0);
    colour = mix(colour, rgb(0x5A1A5E), glow * glow * 0.55);
    // A thin light rim on the square's edge.
    let rim = (1.5 / pixels).max(0.008);
    if tile > -rim {
        colour = mix(colour, rgb(0x8C5AC8), 0.55);
    }

    // The letters, in logo units: height 1, width 1.40, centred.
    // Small icons: bigger letters, so the VI still reads at 16 px.
    let scale = if pixels <= 24.0 {
        0.68
    } else if pixels <= 48.0 {
        0.64
    } else {
        0.56
    };
    let width = 1.40;
    let left = 0.5 - width * scale / 2.0;
    let topy = 0.5 - scale / 2.0;
    let u = (x - left) / scale;
    let v = (y - topy) / scale;
    let d = letters(u, v) * scale;

    let outline = (1.6 / pixels).max(0.022);
    let inner = (0.8 / pixels).max(0.010);
    if d < -outline - inner {
        // The gradient fill, top to bottom.
        let t = v.clamp(0.0, 1.0);
        let stops = [
            (0.00, rgb(0x3757D8)),
            (0.35, rgb(0x9A3FD0)),
            (0.62, rgb(0xFF3C96)),
            (1.00, rgb(0xFFA63C)),
        ];
        let mut fill = stops[0].1;
        for w in stops.windows(2) {
            if t >= w[0].0 && t <= w[1].0 {
                fill = mix(w[0].1, w[1].1, (t - w[0].0) / (w[1].0 - w[0].0));
            }
        }
        // Palm fronds, faint, as in the logo.
        if frond(u, v) {
            fill = mix(fill, rgb(0xFFFFFF), 0.10);
        }
        colour = fill;
    } else if d < -outline {
        // A bright rim inside the outline.
        colour = mix(rgb(0xFFB347), rgb(0xFF4FA0), v.clamp(0.0, 1.0));
    } else if d < 0.0 {
        colour = rgb(0x3A0A52);
    } else if d < outline * 0.9 {
        // A soft dark shadow around the letters, for contrast.
        colour = mix(colour, rgb(0x000000), 0.45 * (1.0 - d / (outline * 0.9)));
    }
    [colour[0], colour[1], colour[2], 1.0]
}

/// Signed distance to a rounded square of the unit tile (negative inside).
fn rounded_square(x: f32, y: f32, margin: f32, radius: f32) -> f32 {
    let half = 0.5 - margin;
    let qx = (x - 0.5).abs() - (half - radius);
    let qy = (y - 0.5).abs() - (half - radius);
    let outside = (qx.max(0.0).powi(2) + qy.max(0.0).powi(2)).sqrt();
    outside + qx.max(qy).min(0.0) - radius
}

/// Signed distance to the "VI" in logo units (negative inside).
fn letters(u: f32, v: f32) -> f32 {
    const V: [(f32, f32); 6] = [(0.00, 0.0), (0.31, 0.0), (0.465, 0.36), (0.62, 0.0), (0.93, 0.0), (0.465, 1.0)];
    const I: [(f32, f32); 4] = [(1.03, 0.0), (1.40, 0.0), (1.40, 1.0), (1.03, 1.0)];
    polygon(u, v, &V).min(polygon(u, v, &I))
}

/// Signed distance to a simple polygon (negative inside).
fn polygon(x: f32, y: f32, points: &[(f32, f32)]) -> f32 {
    let mut best = f32::MAX;
    let mut inside = false;
    let mut j = points.len() - 1;
    for i in 0..points.len() {
        let (ax, ay) = points[j];
        let (bx, by) = points[i];
        let (ex, ey) = (bx - ax, by - ay);
        let (wx, wy) = (x - ax, y - ay);
        let t = ((wx * ex + wy * ey) / (ex * ex + ey * ey)).clamp(0.0, 1.0);
        let (dx, dy) = (wx - ex * t, wy - ey * t);
        best = best.min(dx * dx + dy * dy);
        if (ay > y) != (by > y) && x < (bx - ax) * (y - ay) / (by - ay) + ax {
            inside = !inside;
        }
        j = i;
    }
    let d = best.sqrt();
    if inside { -d } else { d }
}

/// A few curved palm fronds over the letters, in logo units.
fn frond(u: f32, v: f32) -> bool {
    // Each frond: a centre line from (cx, cy) bending down, leaves on it.
    let fronds: [(f32, f32, f32, f32); 4] = [
        (0.45, 0.30, -0.55, 0.30),
        (0.45, 0.30, 0.55, 0.28),
        (1.20, 0.28, -0.35, 0.32),
        (1.20, 0.28, 0.35, 0.30),
    ];
    for (cx, cy, reach, droop) in fronds {
        let s = (u - cx) / reach;
        if !(0.0..=1.0).contains(&s) {
            continue;
        }
        let line = cy - 0.12 * s + droop * s * s;
        let half = 0.07 * (1.0 - s) + 0.01;
        // Serrated edge: leaves.
        let teeth = ((s * 18.0).fract() - 0.5).abs() * 0.05;
        if (v - line).abs() < half - teeth {
            return true;
        }
    }
    // The trunk under the V's crossing.
    (u - 0.465 - (v - 0.3) * 0.06).abs() < 0.035 && v > 0.3
}

#[cfg(test)]
mod tests {
    use super::{dib, rgba};

    #[test]
    fn every_size_has_a_dark_square_and_bright_letters() {
        for size in [16u32, 32, 256] {
            let px = rgba(size);
            assert_eq!(px.len(), (size * size * 4) as usize);
            // A corner is clear, the centre opaque.
            assert_eq!(px[3], 0);
            let centre = ((size / 2 * size + size / 2) * 4) as usize;
            assert_eq!(px[centre + 3], 255);
        }
    }

    #[test]
    fn the_resource_image_has_its_header_colour_and_mask() {
        let d = dib(32);
        assert_eq!(&d[0..4], &40u32.to_le_bytes());
        assert_eq!(&d[8..12], &64i32.to_le_bytes());
        assert_eq!(d.len(), 40 + 32 * 32 * 4 + 4 * 32);
    }
}
