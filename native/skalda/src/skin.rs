use eframe::egui::*;
pub fn r(x: f32, y: f32, w: f32, h: f32) -> Rect {
    Rect::from_min_size(pos2(x, y), vec2(w, h))
}
pub fn col(hex: u32) -> Color32 {
    let [_, r, g, b] = hex.to_be_bytes();
    Color32::from_rgb(r, g, b)
}
pub fn tint(a: Color32, b: Color32, f: f32) -> Color32 {
    a.lerp_to_gamma(b, f)
}
pub fn fonts(ctx: &Context) {
    let mut f = FontDefinitions::default();
    let dir = std::path::PathBuf::from(std::env::var_os("WINDIR").unwrap_or("C:\\Windows".into()))
        .join("Fonts");
    for (name, file) in [
        ("body", "segoeui.ttf"),
        ("bold", "segoeuib.ttf"),
        ("medium", "seguisb.ttf"),
    ] {
        let family = if name == "body" {
            FontFamily::Proportional
        } else {
            FontFamily::Name(name.into())
        };
        let mut names = f.families[&FontFamily::Proportional].clone();
        if let Ok(bytes) = std::fs::read(dir.join(file)) {
            f.font_data
                .insert(name.into(), FontData::from_owned(bytes).into());
            names.insert(0, name.into());
        }
        f.families.insert(family, names);
    }
    for (key, name) in [
        ("cn", "msyh.ttc"),
        ("jp", "YuGothM.ttc"),
        ("kr", "malgun.ttf"),
    ] {
        if let Ok(bytes) = std::fs::read(dir.join(name)) {
            f.font_data
                .insert(key.into(), FontData::from_owned(bytes).into());
            for family in [
                FontFamily::Proportional,
                FontFamily::Monospace,
                FontFamily::Name("bold".into()),
                FontFamily::Name("medium".into()),
            ] {
                f.families.entry(family).or_default().push(key.into());
            }
        }
    }
    ctx.set_fonts(f)
}
pub fn medium(size: f32) -> FontId {
    FontId::new(size, FontFamily::Name("medium".into()))
}
pub fn bold(size: f32) -> FontId {
    FontId::new(size, FontFamily::Name("bold".into()))
}
pub const PAPERS: [(&str, u32, u32, u32); 12] = [
    ("Тёплая бумага", 0xfaf7f1, 0x25201c, 0xFAF7F1),
    ("Пергамент", 0xfcf6e9, 0x272217, 0xF3E3C3),
    ("Песок", 0xfcf5eb, 0x262019, 0xD9C2A0),
    ("Терракота", 0xfcf0e9, 0x291f1a, 0xF4B89A),
    ("Роза", 0xfbf0f1, 0x2a1e20, 0xD8A0A8),
    ("Лаванда", 0xf5f1fc, 0x231e2b, 0xB9A8E0),
    ("Туман", 0xeff6fc, 0x19222c, 0x9CC8EE),
    ("Ладога", 0xeef6f8, 0x192326, 0x7FB7C2),
    ("Мята", 0xedf8f2, 0x192722, 0xA8DCC4),
    ("Шалфей", 0xeef6ea, 0x1c231a, 0xB4C7A4),
    ("Янтарь", 0xfcf9e8, 0x282617, 0xEEE29A),
    ("Графит", 0xf1f1f3, 0x202124, 0x8A8D92),
];
#[derive(Clone, Copy)]
pub struct Skin {
    pub icon: Color32,
    pub hover: Color32,
    pub pressed: Color32,
    pub elev: Color32,
    pub on_accent: Color32,
    pub accent_hover: Color32,
    pub base: Color32,
    pub paper: Color32,
    pub plate: Color32,
    pub well: Color32,
    pub ink: Color32,
    pub muted: Color32,
    pub active: Color32,
    pub accent: Color32,
    pub dark: bool,
}
#[path = "layers.rs"]
mod layers;
pub use layers::*;
impl Skin {
    pub fn text(self, p: &Painter, b: Rect, s: &str, font: FontId, color: Color32) {
        let galley = p.layout_no_wrap(s.to_owned(), font.clone(), color);
        if galley.size().x <= b.width() {
            p.galley(
                pos2(b.left(), b.center().y - galley.size().y / 2.),
                galley,
                color,
            );
        } else {
            let mut job = text::LayoutJob::simple_singleline(s.into(), font, color);
            job.wrap.max_width = b.width().max(0.);
            job.wrap.max_rows = 1;
            job.wrap.break_anywhere = true;
            let g = p.layout_job(job);
            p.galley(pos2(b.left(), b.center().y - g.size().y / 2.), g, color);
        }
    }
    pub fn check(self, ui: &mut Ui, state: &mut bool, label: &str, task: bool) -> Response {
        let color = if task && *state { self.muted } else { self.ink };
        let text = ui.painter().layout(
            label.to_owned(),
            FontId::proportional(if task { 15. } else { 14. }),
            color,
            (ui.available_width() - 28.).max(40.),
        );
        let width = if label.is_empty() {
            22.
        } else {
            text.size().x + 28.
        };
        let (b, mut resp) =
            ui.allocate_exact_size(vec2(width, text.size().y.max(24.)), Sense::click());
        if resp.clicked() {
            *state = !*state;
            resp.mark_changed()
        }
        resp.widget_info(|| {
            WidgetInfo::selected(WidgetType::Checkbox, ui.is_enabled(), *state, label)
        });
        let p = ui.painter();
        let tile = Rect::from_center_size(pos2(b.left() + 10., b.top() + 12.), Vec2::splat(18.));
        let t = fade(ui.ctx(), resp.id.with("check"), *state, 0.21);
        let tile = tile.shrink(if resp.is_pointer_button_down_on() {
            0.8
        } else {
            0.
        });
        shadow(
            p,
            tile,
            R_INNER,
            [0, 3],
            7,
            self.accent.gamma_multiply(0.34 * t),
        );
        p.rect_filled(tile, R_INNER, tint(self.elev, self.accent, t));
        if t < 1. {
            p.rect_stroke(
                tile,
                R_INNER,
                if resp.hovered() {
                    Stroke::new(1.5_f32, self.accent)
                } else {
                    Stroke::new(1.35_f32, self.ink.gamma_multiply(0.25 * (1. - t)))
                },
                StrokeKind::Inside,
            );
        }
        if resp.has_focus() {
            p.rect_stroke(
                tile.expand(2.),
                R_INNER,
                (1.5, self.accent),
                StrokeKind::Inside,
            );
        }
        if t > 0. {
            let c = tile.center();
            let a = c + vec2(-4.3, 0.);
            let mid = c + vec2(-1., 3.);
            let end = c + vec2(4.5, -3.);
            let stroke = Stroke::new(1.6_f32, self.on_accent);
            p.line_segment([a, a.lerp(mid, (t * 3.).min(1.))], stroke);
            if t > 1. / 3. {
                p.line_segment([mid, mid.lerp(end, (t * 1.5 - 0.5).max(0.))], stroke);
            }
        }
        let origin = pos2(b.left() + 28., b.center().y - text.size().y / 2.);
        if task && *state {
            for row in &text.rows {
                let y = origin.y + row.pos.y + row.size.y * 0.55;
                p.hline(origin.x..=origin.x + row.size.x, y, (1., color));
            }
        }
        p.galley(origin, text, color);
        resp.on_hover_cursor(CursorIcon::PointingHand)
    }
    pub fn button(self, ui: &mut Ui, b: Rect, s: &str, tip: &str, active: bool) -> bool {
        let s = crate::locale::tr(s);
        let tip = crate::locale::tr(tip);
        let resp = ui
            .allocate_rect(b, Sense::click())
            .on_hover_text(tip)
            .on_hover_cursor(CursorIcon::PointingHand);
        let p = ui.painter();
        let h = fade(ui.ctx(), resp.id.with("hover"), resp.hovered(), 0.14);
        let rad = if b.height() < 34. { R_INNER } else { R_CONTROL };
        if active {
            p.rect_filled(b, rad, self.active);
        }
        if resp.is_pointer_button_down_on() {
            p.rect_filled(b, rad, self.pressed);
        } else if h > 0. {
            p.rect_filled(b, rad, self.hover.gamma_multiply(h));
        }
        if resp.has_focus() {
            p.rect_stroke(b, rad, (1.5, self.accent), StrokeKind::Inside);
        }
        if let Some(ic) = crate::icons::symbol(s) {
            crate::icons::draw_icon(p, b.center(), ic, self.icon, active);
            return resp.clicked();
        }
        let font = if active {
            bold(12.)
        } else {
            FontId::proportional(13.)
        };
        if p.layout_no_wrap(s.to_owned(), font.clone(), self.ink)
            .size()
            .x
            > b.width() - 6.
        {
            self.text(
                p,
                b.shrink2(vec2(4., 0.)),
                s,
                FontId::proportional(12.),
                self.ink,
            )
        } else {
            p.text(b.center(), Align2::CENTER_CENTER, s, font, self.ink);
        }
        resp.clicked()
    }
}
