type Rgb = [f64; 3];

#[repr(C)]
pub struct Palette {
    top: Rgb,
    mid: Rgb,
    bottom: Rgb,
    a: Rgb,
    b: Rgb,
    glow: Rgb,
    x: f64,
    y: f64,
    radius: f64,
}

fn step(a: f64, b: f64, x: f64) -> f64 {
    let t = ((x - a) / (b - a)).clamp(0., 1.);
    t * t * (3. - 2. * t)
}
fn blend(c: &mut Rgb, src: Rgb, t: f64) {
    if t > 0.0001 {
        for i in 0..3 {
            c[i] = c[i] * (1. - t) + src[i] * t;
        }
    }
}

/// Render a horizontal band into the full BGRA buffer.
/// # Safety
/// Caller supplies a buffer of len bytes with exclusive access to these rows and 21 aligned,
/// initialized doubles for the palette. Neither pointer is retained.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn landscape_v2(
    buf: *mut u8,
    len: i32,
    w: i32,
    h: i32,
    start: i32,
    rows: i32,
    p: *const Palette,
    seed: i32,
    style: i32,
) -> i32 {
    if !(0..=2).contains(&style)
        || buf.is_null()
        || p.is_null()
        || w < 1
        || h < 1
        || start < 0
        || rows < 1
        || start > h - rows
        || w.checked_mul(h).and_then(|n| n.checked_mul(4)) != Some(len)
    {
        return 0;
    }
    let out = unsafe {
        std::slice::from_raw_parts_mut(buf.add((start * w * 4) as usize), (rows * w * 4) as usize)
    };
    let p = unsafe { &*p };
    let phase = [
        (seed % 17) as f64 * 0.37,
        (seed % 23) as f64 * 0.51,
        (seed % 13) as f64 * 0.63,
    ];
    let [a, b, c] = phase;
    let iw = 1. / (w - 1).max(1) as f64;
    let ih = 1. / (h - 1).max(1) as f64;
    let aspect = w as f64 / h as f64;
    let ir = 1. / (p.radius * p.radius).max(0.004);
    // Evaluate the skyline once per column, not once per pixel.
    let ridge: Vec<_> = (0..w)
        .map(|x| {
            let u = x as f64 * iw;
            match style {
                1 => [
                    0.5 + 0.5 * (u * 42. + a).sin() * (u * 19. + b).cos(),
                    0.44 + 0.12 * (u * 5.2 + a).sin() + 0.05 * (u * 9.5).cos(),
                    0.56 + 0.10 * (u * 4.1 + b).cos(),
                    0.75 - 0.09 * (u * 3.7 + a + 1.2).sin(),
                    0.83 - 0.075 * (u * 4.8 + c).sin() - 0.028 * (u * 13.).sin(),
                ],
                2 => [
                    0.54 + 0.08 * (u * 3.1 + c + 0.8).sin(),
                    0.65 + 0.10 * (u * 4.2 + a).sin() + 0.038 * (u * 7.8 + b).cos(),
                    0.81 + 0.075 * (u * 3.4 + b + 2.1).sin(),
                    0.,
                    0.,
                ],
                _ => [
                    0.52 - 0.11 * (u * 3.1 + c + 0.7).sin() - 0.045 * (u * 7.3 + a).cos(),
                    0.63 - 0.13 * (u * 4.4 + a).sin() - 0.055 * (u * 9.1 + b).sin(),
                    0.76 - 0.095 * (u * 5.6 + b + 1.4).sin() - 0.04 * (u * 11.2 + c).cos(),
                    0.87 - 0.065 * (u * 3.8 + c + 2.6).sin() - 0.025 * (u * 14. + a).sin(),
                    0.,
                ],
            }
        })
        .collect();
    for y in start..start + rows {
        let v = y as f64 * ih;
        let fade = step(0.05, 0.22, v);
        let dy = (v - p.y).powi(2);
        for (x, r) in ridge.iter().enumerate() {
            let u = x as f64 * iw;
            let t = (v * 0.84 + u * 0.16 * (v * 3.).min(1.)).clamp(0., 1.);
            let (lo, hi, t) = if t < 0.5 {
                (p.top, p.mid, t * 2.)
            } else {
                (p.mid, p.bottom, (t - 0.5) * 2.)
            };
            let mut rgb = std::array::from_fn(|i| lo[i] + (hi[i] - lo[i]) * t);
            let d2 = ((u - p.x) * (aspect * 0.45)).powi(2) + dy;
            blend(
                &mut rgb,
                p.glow,
                (-d2 * ir).exp() * 0.25 * (0.32 + 0.68 * fade),
            );
            blend(
                &mut rgb,
                p.bottom.map(|m| m * 0.82),
                ((u - 0.5) * 2.).powi(2) * 0.085 * fade,
            );
            if style == 1 {
                blend(
                    &mut rgb,
                    p.a,
                    ((-((v - r[1]) * 5.8).powi(2)).exp() * (0.28 + 0.16 * r[0]) * fade)
                        .clamp(0., 0.46),
                );
                blend(
                    &mut rgb,
                    p.b,
                    (-((v - r[2]) * 7.2).powi(2)).exp() * (0.22 + 0.10 * r[0]) * fade,
                );
                blend(
                    &mut rgb,
                    p.bottom.map(|m| m * 0.78),
                    step(r[3] - 0.010, r[3] + 0.010, v) * 0.42,
                );
                blend(
                    &mut rgb,
                    p.bottom.map(|m| m * 0.62),
                    step(r[4] - 0.008, r[4] + 0.008, v) * 0.76,
                );
            } else if style == 2 {
                let d = (((u - p.x) * aspect).powi(2) + dy).sqrt();
                blend(&mut rgb, p.glow, step(0.22, 0.17, d) * 0.28 * fade);
                blend(&mut rgb, p.a, step(r[0] - 0.014, r[0] + 0.014, v) * 0.13);
                blend(&mut rgb, p.a, step(r[1] - 0.010, r[1] + 0.010, v) * 0.24);
                blend(&mut rgb, p.glow, (-((v - r[1]) * 22.).powi(2)).exp() * 0.16);
                blend(&mut rgb, p.b, step(r[2] - 0.009, r[2] + 0.009, v) * 0.25);
                blend(&mut rgb, p.glow, (-((v - r[2]) * 24.).powi(2)).exp() * 0.14);
            } else {
                let d = (((u - p.x) * aspect).powi(2) + dy).sqrt();
                blend(
                    &mut rgb,
                    p.glow,
                    step(0.21, 0.155, d) * 0.26 * fade + (-d * 5.2).exp() * 0.16 * fade,
                );
                for (i, s) in [0.014, 0.010, 0.008, 0.006].iter().enumerate() {
                    let m = step(r[i] - s, r[i] + s, v);
                    if m <= 0.001 {
                        continue;
                    }
                    blend(
                        &mut rgb,
                        if i < 2 { p.a } else { p.b },
                        m * [0.14, 0.28, 0.40, 0.56][i],
                    );
                    if i == 1 {
                        blend(
                            &mut rgb,
                            p.glow,
                            (-((v - r[i]) * 14.).powi(2)).exp() * 0.13 * m,
                        )
                    }
                    if i == 2 {
                        blend(
                            &mut rgb,
                            p.a,
                            (-((v - r[i]) * 18.).powi(2)).exp() * 0.09 * m,
                        )
                    }
                }
            }
            if v > 0.72 {
                blend(
                    &mut rgb,
                    p.bottom.map(|m| m * 0.76),
                    (v - 0.72) / 0.28 * 0.16,
                )
            }
            let hash = (x as u32)
                .wrapping_mul(374761393)
                .wrapping_add((y as u32).wrapping_mul(668265263))
                .wrapping_add((seed as u32).wrapping_mul(1442695041));
            let hash = (hash ^ (hash >> 13)).wrapping_mul(1274126177);
            let grain = (((hash ^ (hash >> 16)) & 255) as f64 / 255. - 0.5) * 3.6;
            let i = ((y - start) as usize * w as usize + x) * 4;
            let [red, green, blue] = rgb.map(|m| (m + grain).round_ties_even() as u8);
            out[i..i + 4].copy_from_slice(&[blue, green, red, 255]);
        }
    }
    1
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn bands_are_disjoint_and_exact() {
        let p = Palette {
            top: [16.; 3],
            mid: [128.; 3],
            bottom: [180.; 3],
            a: [80.; 3],
            b: [170.; 3],
            glow: [250.; 3],
            x: 0.31,
            y: 0.43,
            radius: 0.12,
        };
        for style in 0..=2 {
            let run = |data: &mut [u8], start, rows| unsafe {
                landscape_v2(
                    data.as_mut_ptr(),
                    data.len() as i32,
                    127,
                    71,
                    start,
                    rows,
                    &p,
                    75,
                    style,
                )
            };
            let mut full = vec![0; 127 * 71 * 4];
            let mut parts = full.clone();
            assert_eq!(run(&mut full, 0, 71), 1);
            assert_eq!(run(&mut parts, 32, 32), 1);
            assert!(parts[..127 * 32 * 4].iter().all(|&b| b == 0));
            assert!(parts[127 * 64 * 4..].iter().all(|&b| b == 0));
            assert_eq!(run(&mut parts, 64, 7), 1);
            assert_eq!(run(&mut parts, 0, 32), 1);
            assert_eq!(parts, full);
            assert_eq!(run(&mut parts, 64, 8), 0);
            assert_eq!(run(&mut parts, -1, 1), 0);
            assert_eq!(run(&mut parts[..100], 0, 1), 0);
            assert_eq!(parts, full);
        }
    }
}
mod shell;

/// A safe, tightly packed RGBA image for the standalone Rust client.
pub fn cover_rgba(w: i32, h: i32, colors: [[u8; 3]; 6], style: i32) -> Option<Vec<u8>> {
    if !(1..=16384).contains(&w) || !(1..=2048).contains(&h) {return None;}
    let [top, mid, bottom, a, b, glow] = colors.map(|rgb| rgb.map(f64::from));
    let p = Palette {top, mid, bottom, a, b, glow, x:0.72,y:0.34,radius:0.22};
    let mut buffer=vec![0; (w*h*4) as usize];
    // Dimensions above bound the allocation and the signed ABI length.
    if unsafe {landscape_v2(buffer.as_mut_ptr(),buffer.len() as i32,w,h,0,h,&p,33,style)}!=1 {return None}
    for pixel in buffer.chunks_exact_mut(4){pixel.swap(0,2);}
    Some(buffer)
}
