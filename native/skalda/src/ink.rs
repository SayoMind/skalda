use crate::skin::*;
use eframe::egui::*;
use serde::{Deserialize, Serialize};

#[derive(Clone, Serialize, Deserialize)]
struct StrokePath {
    points: Vec<[f32; 2]>,
    ink: usize,
    width: f32,
}
#[derive(Clone, Default, Serialize, Deserialize)]
pub struct Drawing {
    paths: Vec<StrokePath>,
    #[serde(skip)]
    redo: Vec<StrokePath>,
    #[serde(skip)]
    tool: usize,
    #[serde(skip)]
    thick: bool,
}
impl Drawing {
    pub fn sample() -> Self {
        let mut value = Self::default();
        for (ink, points) in [
            (
                0,
                vec![
                    [0.08, 0.64],
                    [0.2, 0.36],
                    [0.35, 0.62],
                    [0.51, 0.24],
                    [0.72, 0.67],
                    [0.91, 0.42],
                ],
            ),
            (
                2,
                vec![
                    [0.08, 0.8],
                    [0.91, 0.8],
                    [0.88, 0.76],
                    [0.91, 0.8],
                    [0.88, 0.84],
                ],
            ),
        ] {
            value.paths.push(StrokePath {
                points,
                ink,
                width: 3.,
            });
        }
        value
    }
    pub fn show(&mut self, ui: &mut Ui, s: Skin) -> (bool, bool) {
        let mut changed = false;
        let mut remove = false;
        let colors = [
            s.ink,
            s.accent,
            if s.dark { col(0x9abced) } else { col(0x3764a0) },
            if s.dark { col(0xf49b8b) } else { col(0xb14239) },
        ];
        let w = ui.available_width();
        let h = (w * 0.39).clamp(172., 368.);
        let (b, response) = ui.allocate_exact_size(vec2(w, h), Sense::click_and_drag());
        let painter = ui.painter_at(b);
        painter.rect_filled(b, 10, tint(s.paper, s.plate, 0.52));
        let dots = tint(s.muted, s.paper, 0.71);
        for i in 1..(w / 20.) as i32 {
            for j in 1..(h / 20.) as i32 {
                painter.circle_filled(b.min + vec2(i as f32 * 20., j as f32 * 20.), 1., dots);
            }
        }
        if let Some(pos) = response.interact_pointer_pos() {
            let point = {
                let v = (pos.clamp(b.min, b.max) - b.min) / b.size();
                [v.x, v.y]
            };
            if response.drag_started() || response.clicked() {
                self.redo.clear();
                let first = if response.drag_started() {
                    ui.input(|i| i.pointer.press_origin())
                        .map_or(point, |start| {
                            let v = (start.clamp(b.min, b.max) - b.min) / b.size();
                            [v.x, v.y]
                        })
                } else {
                    point
                };
                self.paths.push(StrokePath {
                    points: vec![first],
                    ink: self.tool,
                    width: if self.thick { 5. } else { 2.25 },
                });
                changed = true
            }
            if response.dragged()
                && let Some(p) = self.paths.last_mut()
                && p.points.last() != Some(&point)
            {
                p.points.push(point);
                changed = true
            }
        }
        response.on_hover_cursor(CursorIcon::Crosshair);
        let scale = |v: &[f32; 2]| b.min + vec2(v[0], v[1]) * b.size();
        for path in &self.paths {
            let ink = colors[path.ink % 4];
            let width = path.width.clamp(1., 8.);
            if path.points.len() == 1 {
                painter.circle_filled(scale(&path.points[0]), width / 2., ink);
            } else {
                painter.add(Shape::line(
                    path.points.iter().map(scale).collect(),
                    (width, ink),
                ));
            }
        }
        ui.add_space(6.);
        let bar = ui.allocate_space(vec2(w, 36.)).1;
        let palette = r(bar.left(), bar.top(), 148., 36.);
        s.raised(ui.painter(), palette, s.plate);
        for (i, c) in colors.iter().enumerate() {
            let chip = r(bar.left() + 2. + 36. * i as f32, bar.top() + 2., 34., 32.);
            let resp = ui
                .interact(chip, ui.make_persistent_id(("pen", i)), Sense::click())
                .on_hover_cursor(CursorIcon::PointingHand);
            if resp.clicked() {
                self.tool = i
            }
            if self.tool == i {
                ui.painter()
                    .rect_filled(chip, crate::skin::R_CONTROL, s.active);
            }
            ui.painter().circle_filled(chip.center(), 6., *c);
        }
        let group = r(bar.right() - 148., bar.top(), 148., 36.);
        s.raised(ui.painter(), group, s.plate);
        for (i, (glyph, name)) in [
            ("\u{e790}", "Толстая линия"),
            ("\u{e7a7}", "Отменить штрих"),
            ("\u{e7a6}", "Повторить штрих"),
            ("\u{e711}", "Убрать рисунок"),
        ]
        .iter()
        .enumerate()
        {
            if s.button(
                ui,
                r(
                    group.left() + 2. + 36. * i as f32,
                    group.top() + 2.,
                    34.,
                    32.,
                ),
                glyph,
                name,
                i == 0 && self.thick,
            ) {
                match i {
                    0 => self.thick ^= true,
                    1 => {
                        if let Some(p) = self.paths.pop() {
                            self.redo.push(p);
                            changed = true
                        }
                    }
                    2 => {
                        if let Some(p) = self.redo.pop() {
                            self.paths.push(p);
                            changed = true
                        }
                    }
                    _ => remove = true,
                }
            }
        }
        ui.add_space(14.);
        (changed, remove)
    }
}
