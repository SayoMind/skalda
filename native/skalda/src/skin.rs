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
        ("icons", "SegoeIcons.ttf"),
    ] {
        let family = if name == "body" {
            FontFamily::Proportional
        } else {
            FontFamily::Name(name.into())
        };
        let mut names = f.families[&FontFamily::Proportional].clone();
        if let Ok(bytes) =
            std::fs::read(dir.join(file)).or_else(|_| std::fs::read(dir.join("segmdl2.ttf")))
        {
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
            ] {
                f.families.entry(family).or_default().push(key.into());
            }
        }
    }
    ctx.set_fonts(f)
}
pub fn bold(size: f32) -> FontId {
    FontId::new(size, FontFamily::Name("bold".into()))
}
pub fn icon(size: f32) -> FontId {
    FontId::new(size, FontFamily::Name("icons".into()))
}
#[derive(Clone, Copy)]
pub struct Skin {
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
impl Skin {
    pub fn new(dark: bool, index: usize) -> Self {
        let pair = |a, b| col(if dark { b } else { a });
        let accent = pair(
            [0x316b50, 0x346799, 0xa84c58, 0x926123][index],
            [0x89c3a2, 0x8dbceb, 0xee939e, 0xe5b572][index],
        );
        let plate = pair(0xf3eee5, 0x39332e);
        Self {
            base: pair(0xdeddd3, 0x1b1b19),
            paper: pair(0xfaf7f1, 0x28231f),
            plate,
            well: pair(0xcecec4, 0x121211),
            ink: pair(0x28241f, 0xf5eee5),
            muted: pair(0x655f57, 0xbeb4a8),
            accent,
            active: tint(plate, accent, if dark { 0.32 } else { 0.22 }),
            dark,
        }
    }
    pub fn shade(self, p: &Painter, b: Rect, radius: u8, depth: u8) {
        let shadow = epaint::Shadow {
            offset: [0, (depth / 3) as i8],
            blur: depth,
            spread: 0,
            color: Color32::from_black_alpha(if self.dark { 137 } else { 46 }),
        };
        p.add(shadow.as_shape(b, CornerRadius::same(radius)));
    }
    pub fn raised(self, p: &Painter, b: Rect, c: Color32) {
        self.shade(p, b, 8, 5);
        p.rect_filled(b, 8, tint(c, Color32::BLACK, 0.17));
        p.rect_filled(
            b.shrink2(vec2(0., 0.9)).translate(vec2(0., -0.8)),
            8,
            tint(c, Color32::WHITE, 0.23),
        );
        p.rect_filled(b.shrink2(vec2(0., 1.4)), 8, c);
    }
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
            FontId::proportional(if task { 16. } else { 14. }),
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
        let fill = if *state {
            self.accent
        } else if resp.hovered() {
            self.active
        } else {
            self.plate
        };
        self.shade(p, tile, 5, 3);
        p.rect_filled(
            tile,
            5,
            tint(fill, self.ink, if *state { 0.12 } else { 0.30 }),
        );
        p.rect_filled(tile.shrink(1.), 4, fill);
        if resp.has_focus() {
            p.rect_stroke(tile.expand(2.), 6, (1., self.accent), StrokeKind::Inside);
        }
        if *state {
            let c = tile.center();
            p.add(Shape::line(
                vec![c + vec2(-4.5, 0.), c + vec2(-1., 3.5), c + vec2(5., -3.5)],
                Stroke::new(1.9_f32, self.paper),
            ));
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
        if resp.is_pointer_button_down_on() {
            p.rect_filled(b, 8, self.well);
        } else if active || resp.hovered() {
            self.raised(p, b, if active { self.active } else { self.plate });
        }
        if resp.has_focus() {
            p.rect_stroke(b, 8, (1., self.accent), StrokeKind::Inside);
        }
        let font = if s.starts_with(|c: char| c >= '\u{e000}') {
            icon(15.)
        } else if active {
            bold(12.)
        } else {
            FontId::proportional(13.)
        };
        if !s.starts_with(|c: char| c >= '\u{e000}')
            && p.layout_no_wrap(s.to_owned(), font.clone(), self.ink)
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
pub fn landscape(ctx: &Context, style: usize, dark: bool) -> (TextureHandle, Color32) {
    let mut colors = match style {
        2 => [
            [55, 77, 78],
            [106, 150, 145],
            [187, 190, 157],
            [100, 208, 161],
            [248, 203, 129],
            [255, 237, 191],
        ],
        3 => [
            [167, 99, 66],
            [216, 148, 97],
            [221, 169, 123],
            [168, 69, 55],
            [113, 59, 46],
            [255, 237, 179],
        ],
        _ => [
            [42, 67, 84],
            [100, 143, 169],
            [214, 205, 181],
            [53, 88, 107],
            [21, 47, 63],
            [255, 222, 159],
        ],
    };
    if dark {
        for v in colors.iter_mut().flatten() {
            *v = (*v as f32 * 0.66) as u8;
        }
    }
    let [r, g, b] = colors[0];
    let top = Color32::from_rgb(r, g, b);
    let raw = skalda_render::cover_rgba(2400, 480, colors, style as i32 - 1).unwrap();
    let image = ColorImage::from_rgba_unmultiplied([2400, 480], &raw);
    (
        ctx.load_texture("landscape", image, TextureOptions::LINEAR),
        top,
    )
}
