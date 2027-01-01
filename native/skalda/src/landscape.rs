use crate::skin::{col, tint};
use eframe::egui::*;

// SVG quadratic and its reflected continuation, evaluated once per column.
fn height(x: f32, [y, cx, cy, mx, my, end]: [f32; 6]) -> f32 {
    let (a, b, c, u, v, w) = if x <= mx {
        (0., cx, mx, y, cy, my)
    } else {
        (mx, 2. * mx - cx, 1000., my, 2. * my - cy, end)
    };
    let t = (x - a)
        / ((b - a)
            + ((b - a).powi(2) + (a - 2. * b + c) * (x - a))
                .max(0.)
                .sqrt());
    u * (1. - t).powi(2) + 2. * v * t * (1. - t) + w * t * t
}
pub fn landscape(ctx: &Context, style: usize, dark: bool) -> (TextureHandle, Color32) {
    let (sky, paths): (_, &[([f32; 6], u32, f32)]) = match style {
        2 => (
            [0x223b3e, 0x2a4a4d, 0x4f817b, 0xc8c4a0],
            &[
                ([156., 270., 116., 560., 150., 130.], 0x325352, 0.72),
                ([186., 320., 158., 620., 182., 164.], 0x213939, 1.),
            ],
        ),
        3 => (
            [0x8b4f35, 0x9c5c3e, 0xce8e5e, 0xf0d1a5],
            &[
                ([152., 260., 114., 540., 146., 128.], 0xb76a45, 0.78),
                ([184., 310., 150., 640., 176., 158.], 0x7d4231, 1.),
            ],
        ),
        _ => (
            [0x284256, 0x2f4d63, 0x6089a3, 0xc8c3b1],
            &[
                ([144., 240., 106., 510., 136., 122.], 0x46657a, 0.65),
                ([172., 290., 130., 590., 162., 150.], 0x2e4757, 0.88),
                ([198., 260., 174., 560., 194., 180.], 0x213441, 1.),
            ],
        ),
    };
    let [a, b, c, d] = sky.map(col);
    let veil = |color| {
        if dark {
            tint(color, col(0x0d1017), 0.34)
        } else {
            color
        }
    };
    let mut pixels = Vec::with_capacity(2000 * 452);
    let ridges: Vec<_> = paths
        .iter()
        .map(|(curve, color, opacity)| {
            (
                (0..2000)
                    .map(|x| height(x as f32 * 0.5 + 0.25, *curve))
                    .collect::<Vec<_>>(),
                col(*color),
                *opacity,
            )
        })
        .collect();
    let mid = if style == 1 { 149.16 } else { 153.68 };
    let (cx, cy, radius, hot, warm, strength, k) = if style == 1 {
        (0.74, 0.62, 0.28, col(0xfff2d6), col(0xf1d9b0), 0.72, 0.46)
    } else {
        (0.58, 0.64, 0.34, col(0x87dfb7), col(0xf1cb84), 0.56, 0.55)
    };
    for j in 0..452 {
        let y = j as f32 * 0.5 + 0.25;
        let base = if y < 50. {
            tint(a, b, y / 50.)
        } else if y < mid {
            tint(b, c, (y - 50.) / (mid - 50.))
        } else {
            tint(c, d, (y - mid) / (226. - mid))
        };
        for i in 0..2000 {
            let mut color = base;
            if style != 3 && y > 65. {
                let t = vec2((i as f32 + 0.5) / 2000. - cx, y / 226. - cy).length() / radius;
                if t < k {
                    color = tint(
                        color,
                        tint(hot, warm, t / k),
                        strength + (0.22 - strength) * t / k,
                    )
                } else if t < 1. {
                    color = tint(color, warm, 0.22 * (1. - t) / (1. - k))
                }
            }
            for (line, ink, opacity) in &ridges {
                if y > line[i] - 0.25 {
                    color = tint(color, *ink, opacity * ((y - line[i]) * 2. + 0.5).min(1.))
                }
            }
            pixels.push(veil(color));
        }
    }
    (
        ctx.load_texture(
            "landscape",
            ColorImage::new([2000, 452], pixels),
            TextureOptions::LINEAR,
        ),
        veil(b),
    )
}
