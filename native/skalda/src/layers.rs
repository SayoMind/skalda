use super::*;
pub const R_SHEET: u8 = 12;
pub const R_CONTROL: u8 = 10;
pub const R_INNER: u8 = 6;
pub const ACCENTS: [&str; 8] = [
    "Клюква",
    "Калина",
    "Охра",
    "Хвойный мох",
    "Ладога",
    "Сланец",
    "Слива",
    "Графит",
];

pub fn alpha(rgb: u32, a: f32) -> Color32 {
    col(rgb).gamma_multiply(a)
}
pub fn ease(t: f32) -> f32 {
    1. - (1. - t.clamp(0., 1.)).powi(3)
}
pub fn duration(seconds: f32) -> f32 {
    static ON: std::sync::LazyLock<bool> = std::sync::LazyLock::new(|| {
        crate::material::motion_allowed() && std::env::var_os("SKALDA_RUST_SHOTS").is_none()
    });
    if *ON { seconds } else { 0. }
}
pub fn fade(ctx: &Context, id: Id, show: bool, secs: f32) -> f32 {
    let t = duration(secs);
    if t == 0. {
        return if show { 1. } else { 0. };
    }
    ease(ctx.animate_bool_with_time(id, show, t))
}
pub fn shadow(p: &Painter, b: Rect, radius: u8, offset: [i8; 2], blur: u8, color: Color32) {
    let sh = epaint::Shadow {
        offset,
        blur,
        spread: 0,
        color,
    };
    p.add(sh.as_shape(b, CornerRadius::same(radius)));
}
pub fn gradient(p: &Painter, b: Rect, rad: u8, top: Color32, bot: Color32) {
    if !b.is_positive() || !p.is_visible() {
        return;
    }
    let mut m = Mesh::default();
    let radius = (rad as f32).min(b.width() * 0.5).min(b.height() * 0.5);
    let mut section = |y: f32, inset: f32| {
        let c = tint(top, bot, y / b.height());
        let start = m.vertices.len() as u32;
        for (x, color) in [
            (b.left() + inset - 0.65, Color32::TRANSPARENT),
            (b.left() + inset + 0.15, c),
            (b.right() - inset - 0.15, c),
            (b.right() - inset + 0.65, Color32::TRANSPARENT),
        ] {
            m.colored_vertex(pos2(x, b.top() + y), color);
        }
        if start > 0 {
            for i in start..start + 3 {
                m.add_triangle(i - 4, i - 3, i);
                m.add_triangle(i, i - 3, i + 1);
            }
        }
    };
    for bottom in [false, true] {
        for i in 0..=10 {
            let u = if bottom { 10 - i } else { i };
            let a = u as f32 * std::f32::consts::FRAC_PI_2 / 10.;
            let dy = radius * (1. - a.cos());
            section(
                if bottom { b.height() - dy } else { dy },
                radius * (1. - a.sin()),
            );
        }
    }
    p.add(m);
}
// Follow the corner tangents so the highlight doesn't stop at a square cap.
fn edge_light(p: &Painter, b: Rect, rad: u8, c: Color32, bottom: bool) {
    let radius = (rad as f32).min(b.width() * 0.5).min(b.height() * 0.5);
    if radius < 1. || !p.is_visible() {
        return;
    }
    let y = if bottom {
        b.bottom() - radius
    } else {
        b.top() + radius
    };
    let sign = if bottom { 1. } else { -1. };
    let mut path = Vec::with_capacity(14);
    for side in [-1., 1.] {
        let x = if side < 0. {
            b.left() + radius
        } else {
            b.right() - radius
        };
        for i in 0..=6 {
            let t = if side < 0. { 6 - i } else { i };
            let a = t as f32 * std::f32::consts::FRAC_PI_3 / 6.;
            path.push(pos2(
                x + side * (radius - 0.5) * a.sin(),
                y + sign * (radius - 0.5) * a.cos(),
            ));
        }
    }
    p.add(Shape::line(path, (1., c)));
}
pub fn rim(p: &Painter, b: Rect, rad: u8, c: Color32) {
    edge_light(p, b, rad, c, false);
}
impl Skin {
    pub fn new(dark: bool, index: usize) -> Self {
        let pick = |a, b| col(if dark { b } else { a });
        let [a, h, d, k] = [
            [0xb3434e, 0x9c3640, 0xdb7177, 0xea848a],
            [0xae4b2b, 0x963e22, 0xd77759, 0xe68b6e],
            [0x915f00, 0x7a5000, 0xbd8734, 0xce9948],
            [0x2e7747, 0x25643b, 0x58a06d, 0x6cb481],
            [0x007577, 0x006163, 0x2aa0a1, 0x3eb4b5],
            [0x356ca6, 0x2b5b8f, 0x5f95cf, 0x73a8e0],
            [0x8d5496, 0x774580, 0xb57dbe, 0xc690cf],
            [0x75665d, 0x62544c, 0x9e8e84, 0xb0a096],
        ][index.min(7)];
        let accent = pick(a, d);
        Self {
            dark,
            accent,
            accent_hover: pick(h, k),
            on_accent: pick(0xfaf7f1, 0x1a1412),
            ink: pick(0x1f1b18, 0xf0ece5),
            muted: pick(0x5a544e, 0xb3ada4),
            icon: pick(0x4e4740, 0xc6bfb6),
            base: pick(0xe3ddd3, 0x11100f),
            paper: pick(0xfaf8f3, 0x211f1c),
            plate: pick(0xf2eee6, 0x2b2824),
            elev: pick(0xffffff, 0x35322d),
            active: accent.gamma_multiply(if dark { 0.24 } else { 0.155 }),
            well: if dark {
                alpha(0, 0.35)
            } else {
                alpha(0x201a14, 0.088)
            },
            hover: if dark {
                alpha(0xfffaf4, 0.095)
            } else {
                alpha(0x201a14, 0.07)
            },
            pressed: if dark {
                alpha(0xfffaf4, 0.155)
            } else {
                alpha(0x201a14, 0.125)
            },
        }
    }
    // The native window shadow also covers the interior. Keep the
    // foreground translucent and independent of the page's paper colour.
    pub fn overlay(self) -> Color32 {
        if self.dark {
            alpha(0x272521, 0.90)
        } else {
            alpha(0xfffdf9, 0.92)
        }
    }
    pub fn overlay_shadow(self) -> epaint::Shadow {
        epaint::Shadow {
            offset: [0, if self.dark { 36 } else { 34 }],
            blur: if self.dark { 78 } else { 74 },
            spread: 0,
            color: if self.dark {
                alpha(0, 0.80)
            } else {
                alpha(0x120e08, 0.28)
            },
        }
    }
    pub fn shade(self, p: &Painter, b: Rect, radius: u8, depth: u8) {
        let dark = self.dark;
        let (y, blur, a, cy, cb, ca) = match (depth, dark) {
            (16.., false) => (14, 44, 0.22, 5, 14, 0.13),
            (16.., true) => (16, 52, 0.72, 5, 16, 0.54),
            (10.., false) => (6, 20, 0.13, 2, 4, 0.075),
            (10.., true) => (8, 24, 0.54, 2, 5, 0.36),
            (_, false) => (5, 16, 0.095, 1, 3, 0.06),
            (_, true) => (6, 18, 0.46, 2, 4, 0.32),
        };
        let c = if dark {
            0
        } else if depth >= 16 {
            0x16100a
        } else {
            0x18120c
        };
        shadow(p, b, radius, [0, y], blur, alpha(c, a));
        shadow(p, b, radius, [0, cy], cb, alpha(c, ca));
        if depth >= 16 {
            if dark {
                shadow(p, b, radius, [-6, 0], 34, alpha(0, 0.50))
            } else {
                shadow(p, b, radius, [-5, 0], 30, alpha(c, 0.15))
            }
        }
    }
    pub fn plate_surface(self, p: &Painter, b: Rect, cover: bool) {
        let (a, z, l) = match (self.dark, cover) {
            (false, false) => (
                alpha(0xfffefb, 0.84),
                alpha(0xf5f1ea, 0.74),
                alpha(0xffffff, 0.88),
            ),
            (false, true) => (
                alpha(0xfdfbf7, 0.86),
                alpha(0xf4efe8, 0.78),
                alpha(0xffffff, 0.52),
            ),
            (true, false) => (
                alpha(0x383430, 0.74),
                alpha(0x282522, 0.66),
                alpha(0xfffaf4, 0.14),
            ),
            (true, true) => (
                alpha(0x24211e, 0.78),
                alpha(0x181614, 0.70),
                alpha(0xfffaf4, 0.12),
            ),
        };
        if cover {
            shadow(
                p,
                b,
                R_CONTROL,
                [0, 6],
                22,
                alpha(0x0a0e14, if self.dark { 0.58 } else { 0.28 }),
            );
            shadow(p, b, R_CONTROL, [0, 2], 5, alpha(0x0a0e14, 0.16));
        } else {
            self.shade(p, b, R_CONTROL, 10);
        }
        gradient(p, b, R_CONTROL, a, z);
        rim(p, b, R_CONTROL, l);
    }
    pub fn recess(self, p: &Painter, b: Rect) {
        p.rect_filled(b, R_CONTROL, self.well);
        self.inner_light(p, b);
    }
    pub fn inner_light(self, p: &Painter, b: Rect) {
        let shadow_color = if self.dark {
            alpha(0, 0.52)
        } else {
            alpha(0x1a140e, 0.11)
        };
        for (i, strength) in [0.95, 0.65, 0.36, 0.14].into_iter().enumerate() {
            rim(
                p,
                b.shrink(i as f32),
                R_CONTROL - i as u8,
                shadow_color.gamma_multiply(strength),
            );
        }
        edge_light(
            p,
            b,
            R_CONTROL,
            alpha(0xffffff, if self.dark { 0.05 } else { 0.46 }),
            true,
        );
    }
    pub fn raised(self, p: &Painter, b: Rect, c: Color32) {
        if c == self.plate {
            self.plate_surface(p, b, false)
        } else {
            p.rect_filled(b, R_CONTROL, c);
            rim(
                p,
                b,
                R_CONTROL,
                alpha(0xffffff, if self.dark { 0.08 } else { 0.34 }),
            );
        }
    }
}
