use crate::skin::*;
use eframe::egui::*;

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Icon {
    Folder,
    Sidebar,
    Search,
    Plus,
    More,
    Doc,
    Table,
    Bulb,
    Star,
    Palette,
    Comment,
    History,
    Undo,
    Redo,
    Min,
    Max,
    Close,
    Templates,
    Trash,
    Wifi,
    Gear,
    Sliders,
    ChevLeft,
    ChevRight,
    ChevDown,
    CloseSm,
    Check,
    Grip,
}

struct Drawing {
    lines: &'static [&'static [(i16, i16)]],
    dots: &'static [(i16, i16, i16)],
}
include!("vectors.rs");

pub fn draw_icon(p: &Painter, c: Pos2, i: Icon, color: Color32, active: bool) {
    use Icon::*;
    let (size, weight) = match i {
        ChevDown | ChevLeft | ChevRight | CloseSm => (12., 1.7),
        Check => (12., 2.2),
        Grip => (15., 1.55),
        _ => (16., 1.55),
    };
    let unit = size / 20.;
    let offset = if i == Grip { 8. } else { 10. };
    let pos = |x: i16, y: i16| c + vec2(x as f32 / 100. - offset, y as f32 / 100. - offset) * unit;
    let paths = paths(i);
    for line in paths.lines {
        let points: Vec<_> = line.iter().map(|&(x, y)| pos(x, y)).collect();
        if active && i == Star {
            let mut mesh = Mesh::default();
            mesh.colored_vertex(c, color.gamma_multiply(0.26));
            for (j, &pt) in points.iter().enumerate() {
                mesh.colored_vertex(pt, color.gamma_multiply(0.26));
                if j > 0 {
                    mesh.add_triangle(0, j as u32, j as u32 + 1)
                }
            }
            p.add(mesh);
        }
        let stroke = Stroke::new(unit * weight, color);
        if points[0] == *points.last().unwrap() && points.len() > 2 {
            p.add(Shape::closed_line(
                points[..points.len() - 1].to_vec(),
                stroke,
            ));
        } else {
            for pt in [points[0], *points.last().unwrap()] {
                p.circle_filled(pt, unit * weight * 0.48, color);
            }
            p.add(Shape::line(points, stroke));
        }
    }
    for &(x, y, r) in paths.dots {
        p.circle_filled(pos(x, y), r as f32 * unit / 100., color);
    }
}

impl Skin {
    pub fn plate_group(self, p: &Painter, b: Rect, cover: bool) -> impl Fn(usize) -> Rect + use<> {
        self.plate_surface(p, b, cover);
        move |i| r(b.left() + 4. + 36. * i as f32, b.top() + 4., 32., 32.)
    }
    pub fn glyph(self, ui: &mut Ui, b: Rect, i: Icon, tip: &str, active: bool) -> Response {
        let tip = crate::locale::tr(tip);
        let resp = ui
            .allocate_rect(b, Sense::click())
            .on_hover_text(tip)
            .on_hover_cursor(CursorIcon::PointingHand);
        resp.widget_info(|| WidgetInfo::labeled(WidgetType::Button, ui.is_enabled(), tip));
        let p = ui.painter();
        let h = fade(ui.ctx(), resp.id.with("over"), resp.hovered(), 0.14);
        let push = fade(
            ui.ctx(),
            resp.id.with("press"),
            resp.is_pointer_button_down_on(),
            0.11,
        );
        let primary = i == Icon::Plus && b.height() == 36.;
        let rad = if b.height() > 34. { R_CONTROL } else { R_INNER };
        let mut color = tint(self.icon, self.ink, h);
        if primary {
            let b = b.shrink(push);
            let tint = tint(self.accent, self.accent_hover, h);
            shadow(
                p,
                b,
                R_CONTROL,
                [0, 4],
                12,
                if self.dark {
                    alpha(0, 0.4)
                } else {
                    self.accent.gamma_multiply(0.34)
                },
            );
            p.rect_filled(b, R_CONTROL, tint);
            rim(
                p,
                b,
                R_CONTROL,
                alpha(0xffffff, if self.dark { 0.18 } else { 0.28 }),
            );
            color = self.on_accent;
        } else if i == Icon::Close && h > 0. {
            p.rect_filled(b, rad, alpha(0xc42b1c, h));
            color = tint(color, Color32::WHITE, h);
        } else {
            if active {
                p.rect_filled(
                    b,
                    rad,
                    self.accent
                        .gamma_multiply(if b.height() == 30. { 0.22 } else { 0.16 }),
                );
                color = self.accent;
            }
            if h > 0. {
                p.rect_filled(
                    b,
                    rad,
                    if b.height() == 30. {
                        self.accent.gamma_multiply(h * 0.14)
                    } else {
                        self.hover.gamma_multiply(h)
                    },
                );
            }
            if push > 0. {
                p.rect_filled(b, rad, self.pressed.gamma_multiply(push));
            }
        }
        draw_icon(p, b.center(), i, color, active);
        if resp.has_focus() {
            p.rect_stroke(
                b,
                rad,
                (1.5, if primary { self.on_accent } else { self.accent }),
                StrokeKind::Inside,
            );
        }
        resp
    }
    pub fn picker_strip(self, ui: &mut Ui, b: Rect, labels: &[&str], mode: &mut usize) {
        let key = ui.next_auto_id().with("segments");
        let p = ui.painter().clone();
        self.recess(&p, b);
        let space = b.width() - 8.;
        let starts: Vec<f32> = if labels.len() == 6 {
            let mut edges = vec![0.];
            for &label in labels {
                let width = p
                    .layout_no_wrap(crate::locale::tr(label).into(), medium(12.5), self.ink)
                    .size()
                    .x;
                edges.push(edges.last().unwrap() + 24. + width);
            }
            let scale = space / edges.last().unwrap();
            edges.iter().map(|x| (x * scale).round()).collect()
        } else {
            (0..=labels.len())
                .map(|i| (space * i as f32 / labels.len() as f32).round())
                .collect()
        };
        let rect = |i: usize| {
            r(
                b.left() + 4. + starts[i],
                b.top() + 4.,
                starts[i + 1] - starts[i],
                28.,
            )
        };
        if *mode < labels.len() {
            let time = duration(0.24);
            let mut slot = rect(*mode);
            if time > 0. {
                slot.min.x = ui
                    .ctx()
                    .animate_value_with_time(key, slot.min.x - b.left(), time)
                    + b.left();
                slot.max.x =
                    ui.ctx()
                        .animate_value_with_time(key.with("end"), slot.max.x - b.left(), time)
                        + b.left();
            }
            shadow(
                &p,
                slot,
                R_INNER,
                [0, 3],
                9,
                if self.dark {
                    alpha(0, 0.44)
                } else {
                    alpha(0x18120c, 0.12)
                },
            );
            gradient(
                &p,
                slot,
                R_INNER,
                if self.dark {
                    col(0x3a3732)
                } else {
                    Color32::WHITE
                },
                if self.dark {
                    col(0x2f2c28)
                } else {
                    col(0xf5f1e9)
                },
            );
            rim(
                &p,
                slot,
                R_INNER,
                alpha(0xffffff, if self.dark { 0.12 } else { 0.95 }),
            );
        }
        for (i, &label) in labels.iter().enumerate() {
            let tile = rect(i);
            let resp = ui
                .allocate_rect(tile, Sense::click())
                .on_hover_cursor(CursorIcon::PointingHand);
            let text = crate::locale::tr(label);
            let font = if labels.len() == 6 {
                if *mode == i {
                    medium(12.5)
                } else {
                    FontId::proportional(12.5)
                }
            } else if *mode == i {
                bold(12.)
            } else {
                FontId::proportional(12.)
            };
            let c = if *mode == i {
                self.accent
            } else if resp.hovered() {
                self.ink
            } else {
                self.muted
            };
            if p.layout_no_wrap(text.into(), font.clone(), c).size().x > tile.width() - 3. {
                self.text(&p, tile.shrink(2.), text, font, c);
                resp.clone().on_hover_text(text);
            } else {
                p.text(tile.center(), Align2::CENTER_CENTER, text, font, c);
            }
            if resp.has_focus() {
                p.rect_stroke(tile, R_INNER, (1.5, self.accent), StrokeKind::Inside);
            }
            if resp.clicked() {
                *mode = i;
            }
        }
    }
}

pub fn symbol(s: &str) -> Option<Icon> {
    use Icon::*;
    Some(match s {
        "" => ChevDown,
        "" => ChevLeft,
        "" => ChevRight,
        "" => Plus,
        "" => Check,
        "" => Doc,
        "" | "" => Star,
        "" | "" | "" => Palette,
        "" => Comment,
        "" => History,
        "" => Sliders,
        "" => More,
        "" => Undo,
        "" => Redo,
        "" => CloseSm,
        _ => return None,
    })
}
