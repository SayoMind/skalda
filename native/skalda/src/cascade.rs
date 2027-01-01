use super::*;
use landscape::landscape;

struct Surface {
    art: Option<(TextureHandle, Rect)>,
    tone: Color32,
    photo: bool,
}
impl Surface {
    fn paint(&self, p: &Painter, b: Rect, radius: CornerRadius, canvas: Rect, dark: bool) {
        if let Some((tex, crop)) = &self.art {
            let map = emath::RectTransform::from_to(canvas, *crop);
            p.add(
                epaint::RectShape::filled(b, radius, Color32::WHITE)
                    .with_texture(tex.id(), map.transform_rect(b)),
            );
            if self.photo && dark {
                p.rect_filled(b, radius, alpha(0x0d1017, 0.38));
            }
        } else {
            p.rect_filled(b, radius, self.tone);
        }
    }
}
fn paper(s: Skin, page: &model::Page) -> Color32 {
    let (_, l, d, _) = PAPERS.get(page.background).unwrap_or(&PAPERS[0]);
    if page.background == 0 {
        s.paper
    } else {
        col(if s.dark { *d } else { *l })
    }
}
impl Client {
    fn surface(&mut self, ctx: &Context, s: Skin, id: usize, canvas: Rect) -> Surface {
        let page = &self.book.pages[id];
        if let Some(tex) = self.media.cover(ctx, page, &self.path) {
            let ratio = canvas.aspect_ratio() / (tex.size_vec2().x / tex.size_vec2().y);
            let crop =
                Rect::from_center_size(pos2(0.5, 0.5), vec2(ratio.min(1.), (1. / ratio).min(1.)));
            Surface {
                art: Some((tex, crop)),
                tone: s.paper,
                photo: true,
            }
        } else if (1..=3).contains(&page.cover) {
            let slot = page.cover - 1 + 3 * usize::from(s.dark);
            let (tex, tone) = self.materials.covers[slot]
                .get_or_insert_with(|| landscape(ctx, page.cover, s.dark));
            Surface {
                art: Some((tex.clone(), r(0., 0., 1., 1.))),
                tone: *tone,
                photo: false,
            }
        } else {
            Surface {
                art: None,
                tone: paper(s, page),
                photo: false,
            }
        }
    }
    pub(super) fn cascade(&mut self, ui: &mut Ui, mut s: Skin, b: Rect) -> (Skin, Rect, bool) {
        let current = self.book.active;
        let p = ui.painter().clone();
        let canvas = r(b.left() + 3., 10., b.width() - 6., 226.);
        let mut surface = self.surface(ui.ctx(), s, current, canvas);
        if self.panel == Panel::Settings {
            surface = Surface {
                art: None,
                tone: s.paper,
                photo: false,
            };
        }
        let covered = surface.art.is_some();
        let banner = r(
            canvas.left(),
            60.,
            canvas.width(),
            if covered { 176. } else { 68. },
        );
        let n = self.book.tabs.len();
        let selected = self
            .book
            .tabs
            .iter()
            .position(|&i| i == current)
            .unwrap_or_default();
        let right = b.right()
            - 19.
            - if ui.ctx().content_rect().width() <= 960. {
                112.
            } else {
                184.
            };
        let room = right - canvas.left() - 52.;
        let overflow = n as f32 * 112. > room;
        let available = room - if overflow { 72. } else { 0. };
        let count = n.min(if overflow {
            ((available / 136.) as usize).max(1)
        } else {
            n
        });
        self.first = self
            .first
            .min(n - count)
            .clamp((selected + 1).saturating_sub(count), selected);
        let active = selected - self.first;
        // CSS flex bases 138/112, growth 1.25/1. Only the free space is weighted.
        let rear_count = (count - 1) as f32;
        let overlap = 7. * rear_count
            - if active > 0 { 7. } else { 0. }
            - if active + 1 < count { 3. } else { 0. };
        let total = available + overlap;
        let extra = (total - 138. - 112. * rear_count) / (1.25 + rear_count);
        let front = (138. + 1.25 * extra).min(215.).min(available);
        let fill = (total - front) / rear_count.max(1.);
        let mut x = canvas.left();
        let mut tabs = Vec::with_capacity(count);
        for j in 0..count {
            if j > 0 && j != active {
                x -= if j == active + 1 { 4. } else { 7. };
            }
            let width = if j == active { front } else { fill.min(196.) };
            let y = if j == active { 10. } else { 18. };
            tabs.push(r(x, y, width.floor(), 60. - y));
            x += width.floor();
        }
        let radius = CornerRadius {
            nw: R_CONTROL,
            ne: R_CONTROL,
            sw: 0,
            se: 0,
        };
        let mut pending = None;
        let mut remove = None;
        for j in (0..count).rev().filter(|j| *j != active).chain([active]) {
            let id = self.book.tabs[self.first + j];
            let tab = tabs[j];
            let on = j == active;
            if on {
                let mut shape = CornerRadius::same(R_SHEET);
                if j == 0 {
                    shape.nw = 0;
                }
                s.shade(&p, banner, R_SHEET, 15);
                s.shade(&p, tab, R_CONTROL, 12);
                surface.paint(&p, banner, shape, canvas, s.dark);
                let mut cap = tab;
                cap.max.y += 1.;
                surface.paint(&p, cap, radius, canvas, s.dark);
                for (x, dir) in [(tab.left(), -1.), (tab.right(), 1.)] {
                    if dir < 0. && j == 0 {
                        continue;
                    }
                    let photo =
                        surface
                            .art
                            .as_ref()
                            .filter(|_| surface.photo)
                            .map(|(tex, crop)| {
                                (tex.id(), emath::RectTransform::from_to(canvas, *crop))
                            });
                    material::shoulder(&p, x, 60., dir, surface.tone, photo, s.dark);
                }
            } else {
                let mut tail = tab;
                tail.max.y += 16.;
                let rear = self.surface(ui.ctx(), s, id, tail);
                shadow(
                    &p,
                    tail,
                    R_CONTROL,
                    [3, 1],
                    9,
                    if s.dark {
                        alpha(0, 0.42)
                    } else {
                        alpha(0x281a0b, 0.16)
                    },
                );
                if rear.art.is_some() {
                    rear.paint(&p, tail, radius, tail, s.dark);
                    p.rect_filled(
                        tail,
                        radius,
                        if s.dark {
                            alpha(0x141210, 0.62)
                        } else {
                            alpha(0xf8f4ee, 0.68)
                        },
                    );
                } else {
                    let spine = match (self.book.pages[id].background, s.dark) {
                        (0, true) => col(0x2b2824),
                        (0, false) => col(0xece8df),
                        (4, true) => col(0x221718),
                        (4, false) => col(0xf2dfe1),
                        _ => tint(rear.tone, col(0x170f0b), if s.dark { 0.32 } else { 0.06 }),
                    };
                    p.rect_filled(tail, radius, spine);
                }
                let hover = fade(
                    ui.ctx(),
                    Id::new(("rear", id)),
                    ui.rect_contains_pointer(tab),
                    0.16,
                );
                if hover > 0. {
                    p.rect_filled(tail, radius, alpha(0xffffff, hover * 0.08));
                }
                gradient(
                    &p,
                    r(tab.left(), 43., tab.width(), 17.),
                    0,
                    Color32::TRANSPARENT,
                    if s.dark {
                        alpha(0, 0.44)
                    } else {
                        alpha(0x331906, 0.13)
                    },
                );
            }
            let text = if on && covered {
                col(0xfaf6f0)
            } else if on {
                s.ink
            } else {
                s.muted
            };
            let left = tab.left() + if on || j == 0 { 18. } else { 24. };
            let page = &self.book.pages[id];
            draw_icon(
                &p,
                pos2(left, tab.center().y),
                sidebar::page_icon(page, false),
                if on && !covered { s.accent } else { text },
                false,
            );
            s.text(
                &p,
                r(
                    left + 15.,
                    tab.top(),
                    tab.right() - left - 44.,
                    tab.height(),
                ),
                page.name(),
                if on { bold(13.) } else { medium(12.5) },
                text,
            );
            let resp = ui
                .allocate_rect(
                    r(tab.left(), tab.top(), tab.width() - 28., tab.height()),
                    Sense::click(),
                )
                .on_hover_text(page.name());
            if resp.clicked() && (!on || self.panel == Panel::Settings) {
                pending = Some(id)
            }
            let close = r(tab.right() - 28., tab.center().y - 12., 23., 24.);
            if n > 1 {
                let hit = ui
                    .allocate_rect(close, Sense::click())
                    .on_hover_text("Закрыть вкладку");
                if hit.hovered() {
                    p.rect_filled(
                        close,
                        R_INNER,
                        if on && covered {
                            alpha(0xffffff, 0.2)
                        } else {
                            s.hover
                        },
                    );
                }
                if on || hit.hovered() || resp.hovered() {
                    draw_icon(&p, close.center(), Icon::CloseSm, text, false)
                }
                if hit.clicked() || resp.middle_clicked() {
                    remove = Some(id)
                }
            }
        }
        let bw = if overflow { 112. } else { 40. };
        let slots = s.plate_group(&p, r(right - bw, 15., bw, 40.), false);
        if overflow {
            let wheel = if ui.rect_contains_pointer(r(canvas.left(), 10., available, 50.)) {
                ui.input(|i| i.raw_scroll_delta.y + i.raw_scroll_delta.x)
            } else {
                0.
            };
            for k in 0..2 {
                let next = if k == 0 {
                    selected.saturating_sub(1)
                } else {
                    (selected + 1).min(n - 1)
                };
                let clicked = ui
                    .add_enabled_ui(selected != next, |ui| {
                        s.glyph(
                            ui,
                            slots(k),
                            if k == 0 {
                                Icon::ChevLeft
                            } else {
                                Icon::ChevRight
                            },
                            if k == 0 {
                                "Предыдущая вкладка"
                            } else {
                                "Следующая вкладка"
                            },
                            false,
                        )
                    })
                    .inner
                    .clicked();
                if next != selected && (clicked || if k == 0 { wheel > 0. } else { wheel < 0. }) {
                    pending = Some(self.book.tabs[next]);
                }
            }
        }
        if s.glyph(
            ui,
            slots(if overflow { 2 } else { 0 }),
            Icon::Plus,
            "Новая страница",
            false,
        )
        .clicked()
        {
            self.create(false);
            ui.ctx().request_discard("create tab")
        } else if let Some(i) = remove {
            self.close(i, false);
            ui.ctx().request_discard("close tab")
        } else if let Some(i) = pending {
            self.open(i);
            ui.ctx().request_discard("switch tabs")
        }
        if current == self.book.active {
            self.page_bar(ui, s, banner, covered);
            if self.panel != Panel::Settings {
                s.paper = paper(s, &self.book.pages[current]);
            }
        }
        (s, banner, covered)
    }
    fn page_bar(&mut self, ui: &mut Ui, s: Skin, banner: Rect, covered: bool) {
        let id = self.book.active;
        let rect = r(banner.right() - 192., 68., 184., 40.);
        let hover = banner;
        let show = !covered
            || self.panel != Panel::None
            || if self.shots.is_some() {
                self.force_bar
            } else {
                ui.rect_contains_pointer(hover)
                    || ui.input(|i| i.key_pressed(Key::Tab))
                    || ui.memory(|m| m.focused()).is_some_and(|id| {
                        ui.ctx()
                            .data(|d| d.get_temp::<bool>(id))
                            .unwrap_or_default()
                    })
            };
        let obscured = matches!(self.panel, Panel::Comments | Panel::History | Panel::Links);
        let t = fade(ui.ctx(), Id::new(("pagebar", id)), show && !obscured, 0.18);
        if !covered {
            let parent = self.book.pages[id]
                .parent
                .map(|i| self.book.pages[i].name())
                .unwrap_or("Пространство");
            s.text(
                ui.painter(),
                r(
                    banner.left() + 20.,
                    68.,
                    (banner.width() - 240.).max(1.),
                    40.,
                ),
                &format!(
                    "{}   /   {}",
                    parent,
                    if self.panel == Panel::Settings {
                        "Настройки"
                    } else {
                        self.book.pages[id].name()
                    }
                ),
                FontId::proportional(13.),
                s.muted,
            );
        }
        if t <= 0. {
            return;
        }
        ui.scope_builder(UiBuilder::new().max_rect(rect), |ui| {
            ui.set_opacity(t);
            let slots = s.plate_group(
                ui.painter(),
                rect.translate(vec2(0., -5. * (1. - t))),
                covered,
            );
            for (i, (ic, tip, panel)) in [
                (Icon::Star, "Избранное", Panel::None),
                (Icon::Palette, "Оформление страницы", Panel::Appearance),
                (Icon::Comment, "Комментарии", Panel::Comments),
                (Icon::History, "История версий", Panel::History),
                (Icon::More, "Действия со страницей", Panel::Actions),
            ]
            .into_iter()
            .enumerate()
            {
                let active = if i == 0 {
                    self.book.pages[id].favorite
                } else {
                    self.panel == panel
                };
                let hit = s.glyph(ui, slots(i), ic, tip, active);
                ui.ctx().data_mut(|d| d.insert_temp(hit.id, true));
                if hit.clicked() {
                    if i == 0 {
                        self.book.pages[id].favorite ^= true;
                        self.change()
                    } else {
                        if i == 2 && self.edit {
                            self.drafts.entry(id).or_default().quote =
                                editor::selected(ui.ctx(), id, &self.book.pages[id].text);
                        }
                        if panel == Panel::Appearance {
                            self.appearance_section = 0;
                        }
                        self.panel = if active { Panel::None } else { panel };
                    }
                }
            }
        });
    }
}
