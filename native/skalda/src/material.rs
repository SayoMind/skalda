use crate::skin::*;
use eframe::egui::*;
use raw_window_handle::{HasWindowHandle, RawWindowHandle};

#[link(name = "dwmapi")]
unsafe extern "system" {
    fn DwmSetWindowAttribute(hwnd: isize, attr: u32, data: *const i32, len: u32) -> i32;
    fn DwmExtendFrameIntoClientArea(hwnd: isize, margins: *const [i32; 4]) -> i32;
}
#[link(name = "user32")]
unsafe extern "system" {
    fn SystemParametersInfoW(action: u32, param: u32, data: *mut i32, flags: u32) -> i32;
}
pub fn motion_allowed() -> bool {
    let mut enabled = 1;
    unsafe {
        SystemParametersInfoW(0x1042, 0, &mut enabled, 0);
    }
    enabled != 0
}
pub fn backdrop(frame: &eframe::Frame, dark: bool, mode: i32) -> bool {
    let Ok(handle) = frame.window_handle() else {
        return false;
    };
    let RawWindowHandle::Win32(win) = handle.as_raw() else {
        return false;
    };
    let hwnd = win.hwnd.get();
    // DWMWA_USE_IMMERSIVE_DARK_MODE, WINDOW_CORNER_PREFERENCE and SYSTEMBACKDROP_TYPE.
    unsafe {
        DwmSetWindowAttribute(hwnd, 20, &i32::from(dark), 4);
        DwmSetWindowAttribute(hwnd, 33, &2, 4);
        (DwmSetWindowAttribute(hwnd, 38, &mode, 4) >= 0
            || (mode != 1 && DwmSetWindowAttribute(hwnd, 38, &2, 4) >= 0))
            // Extending the non-client area also composites a second set of caption buttons.
            && DwmExtendFrameIntoClientArea(hwnd, &[0; 4]) >= 0
    }
}
#[derive(Default)]
pub struct Materials {
    pub backdrop: Option<(bool, i32, bool)>,
    tiles: std::collections::HashMap<Color32, TextureHandle>,
    pub covers: [Option<(TextureHandle, Color32)>; 6],
}
impl Materials {
    pub fn base(&self, s: Skin) -> Color32 {
        match self.backdrop {
            // Acrylic already has a system tint. Compensate before applying the 54% veil.
            Some((dark, 3, true)) if dark == s.dark => {
                alpha(if dark { 0x050403 } else { 0xbdb9b2 }, 138. / 255.)
            }
            Some((dark, 4, true)) if dark == s.dark => {
                alpha(if dark { 0x121110 } else { 0xeeeae2 }, 138. / 255.)
            }
            _ => s.base,
        }
    }
    pub fn paper(&mut self, p: &Painter, b: Rect, s: Skin, grain: bool) {
        if !grain {
            p.rect_filled(b, R_SHEET, s.paper);
            return;
        }
        let t = self.tiles.entry(s.paper).or_insert_with(|| {
            let mut rng = 713145u32;
            let mut next = || {
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                (rng >> 24) as i32
            };
            let mut rgb = Vec::with_capacity(256 * 256 * 3);
            for _ in 0..256 * 256 {
                let grain =
                    ((next() + next() - 255) as f32 * 0.24 * if s.dark { 0.034 } else { 0.04 })
                        .round() as i32;
                for c in s.paper.to_array().into_iter().take(3) {
                    rgb.push((i32::from(c) + grain).clamp(0, 255) as u8)
                }
            }
            p.ctx().load_texture(
                "cotton",
                ColorImage::from_rgb([256, 256], &rgb),
                TextureOptions::LINEAR_REPEAT,
            )
        });
        let size = b.size() * p.pixels_per_point() / 256.;
        p.add(
            epaint::RectShape::filled(b, R_SHEET, Color32::WHITE)
                .with_texture(t.id(), Rect::from_min_size(Pos2::ZERO, size)),
        );
    }
}

// Fill each inside quarter-circle using a triangle strip. The tab overlaps the
// body by one point so neither rounding nor fractional DPI exposes the desktop.
pub fn shoulder(
    p: &Painter,
    x: f32,
    y: f32,
    dir: f32,
    color: Color32,
    photo: Option<(TextureId, emath::RectTransform)>,
    dark: bool,
) {
    let mut mesh = Mesh::default();
    for i in 0..=16 {
        let a = i as f32 * std::f32::consts::FRAC_PI_2 / 16.;
        let u = x + dir * 10. * (1. - a.cos());
        let v = y - 10. * (1. - a.sin());
        mesh.colored_vertex(pos2(u, y + 1.), color);
        mesh.colored_vertex(pos2(u, v), color);
        mesh.colored_vertex(pos2(u + dir * a.cos(), v - a.sin()), Color32::TRANSPARENT);
        if i > 0 {
            let k = (i - 1) * 3;
            for j in [k, k + 1] {
                mesh.add_triangle(j, j + 1, j + 3);
                mesh.add_triangle(j + 1, j + 3, j + 4);
            }
        }
    }
    if let Some((id, map)) = photo {
        let mut texture = mesh.clone();
        texture.texture_id = id;
        for v in &mut texture.vertices {
            v.uv = map * v.pos;
            if v.color != Color32::TRANSPARENT {
                v.color = Color32::WHITE;
            }
        }
        p.add(texture);
        if !dark {
            return;
        }
        for v in &mut mesh.vertices {
            if v.color != Color32::TRANSPARENT {
                v.color = alpha(0x0d1017, 0.38)
            }
        }
    }
    p.add(mesh);
}
