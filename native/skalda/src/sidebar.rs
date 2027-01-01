use super::*;
pub(super) fn page_icon(page: &model::Page, branch: bool) -> Icon {
    if page.tracker.is_some() {
        Icon::Table
    } else if branch {
        Icon::Folder
    } else if page.cover == 2 {
        Icon::Bulb
    } else {
        Icon::Doc
    }
}
fn dot(page: &model::Page) -> Option<Color32> {
    match (page.cover, page.background) {
        (1, _) => Some(col(0x4e7996)),
        (2, _) => Some(col(0x4c9a74)),
        (3, _) => Some(col(0xc27a50)),
        (_, 0) => None,
        (_, i) => Some(col(PAPERS[i].3)),
    }
}
impl Client {
    fn footer(&mut self, ui: &mut Ui, s: Skin, w: f32, h: f32, rail: bool) {
        let dock = if rail {
            r(15., h - 202., 38., 148.)
        } else {
            r(w - 144., h - 48., 132., 36.)
        };
        let p = ui.painter().clone();
        shadow(
            &p,
            dock,
            R_CONTROL,
            [0, 3],
            10,
            if s.dark {
                alpha(0, 0.26)
            } else {
                s.accent.gamma_multiply(0.08)
            },
        );
        p.rect_filled(
            dock,
            R_CONTROL,
            s.accent.gamma_multiply(if s.dark { 0.20 } else { 0.14 }),
        );
        rim(
            &p,
            dock,
            R_CONTROL,
            alpha(0xffffff, if s.dark { 0.09 } else { 0.42 }),
        );
        for (i, (ic, tip, on)) in [
            (Icon::Templates, "Шаблоны", self.panel == Panel::Templates),
            (Icon::Trash, "Корзина", self.mode == 3),
            (
                Icon::Wifi,
                "Совместная работа",
                self.sharing.visible || self.sharing.active(),
            ),
            (Icon::Gear, "Настройки", self.panel == Panel::Settings),
        ]
        .into_iter()
        .enumerate()
        {
            let a = 3. + i as f32 * if rail { 37. } else { 32. };
            let tile = if rail {
                r(18., dock.top() + a, 32., 30.)
            } else {
                r(dock.left() + a, dock.top() + 3., 30., 30.)
            };
            if s.glyph(ui, tile, ic, tip, on).clicked() {
                match i {
                    0 => self.panel = if on { Panel::None } else { Panel::Templates },
                    1 => {
                        self.mode = if on { 0 } else { 3 };
                        self.query.clear();
                        self.panel = Panel::None;
                    }
                    2 => {
                        self.sharing.visible ^= true;
                        self.panel = Panel::None
                    }
                    _ => self.panel = if on { Panel::None } else { Panel::Settings },
                }
            }
        }
        let b = if rail {
            r(16., h - 50., 36., 34.)
        } else {
            r(12., h - 48., w - 163., 36.)
        };
        let center = if rail {
            b.center()
        } else {
            pos2(30., b.center().y)
        };
        let name = if self.shots.is_some() {
            "Саша".into()
        } else {
            std::env::var("USERNAME").unwrap_or("Я".into())
        };
        let resp = ui.allocate_rect(b, Sense::click()).on_hover_text(&name);
        if resp.hovered() {
            p.rect_filled(b, R_CONTROL, s.hover);
        }
        p.circle_filled(center, if rail { 13. } else { 14. }, s.accent);
        p.text(
            center,
            Align2::CENTER_CENTER,
            name.chars()
                .next()
                .unwrap_or('Я')
                .to_uppercase()
                .to_string(),
            bold(12.),
            s.on_accent,
        );
        p.circle_filled(center + vec2(11., 10.), 5., s.paper);
        p.circle_filled(center + vec2(11., 10.), 4., col(0x2e8b52));
        if !rail && w > 250. {
            s.text(
                &p,
                r(52., b.top(), b.width() - 41., 36.),
                &name,
                FontId::proportional(13.),
                s.ink,
            );
        }
        let mut toggle = false;
        Popup::menu(&resp).show(|ui| {
            ui.set_width(206.);
            ui.label(&name);
            if journal::action(ui, s, "Сменить тему", false) {
                toggle = true;
                ui.close()
            }
            if journal::action(ui, s, "Настройки", false) {
                self.panel = Panel::Settings;
                ui.close()
            }
        });
        if toggle {
            self.book.system_theme = false;
            self.book.dark ^= true;
            self.change()
        }
    }
    fn rail(&mut self, ui: &mut Ui, s: Skin, h: f32) {
        let b = r(10., 10., 48., h - 20.);
        let p = ui.painter();
        s.shade(p, b, R_SHEET, 9);
        let (a, z) = if s.dark {
            (alpha(0x2e2b27, 0.44), alpha(0x201e1b, 0.36))
        } else {
            (alpha(0xfefcf8, 0.46), alpha(0xf4efe7, 0.36))
        };
        gradient(p, b, R_SHEET, a, z);
        rim(
            p,
            b,
            R_SHEET,
            alpha(0xffffff, if s.dark { 0.09 } else { 0.56 }),
        );
        if s.glyph(
            ui,
            r(16., 16., 36., 34.),
            Icon::Sidebar,
            "Развернуть панель",
            false,
        )
        .clicked()
        {
            self.compact = false
        }
        if s.glyph(ui, r(16., 55., 36., 34.), Icon::Search, "Поиск", false)
            .clicked()
        {
            self.find = true;
            self.compact = false
        }
        if s.glyph(
            ui,
            r(16., 94., 36., 36.),
            Icon::Plus,
            "Новая страница",
            false,
        )
        .clicked()
        {
            self.create(false)
        }
        ui.scope_builder(
            UiBuilder::new().max_rect(r(16., 144., 36., h - 358.)),
            |ui| {
                ui.spacing_mut().item_spacing.y = 4.;
                ScrollArea::vertical()
                    .id_salt("shortcuts")
                    .scroll_bar_visibility(scroll_area::ScrollBarVisibility::AlwaysHidden)
                    .show_rows(ui, 34., self.book.tabs.len(), |ui, range| {
                        for j in range {
                            let i = self.book.tabs[j];
                            let page = &self.book.pages[i];
                            let b = Rect::from_min_size(ui.next_widget_position(), vec2(36., 34.));
                            let hit = s.glyph(
                                ui,
                                b,
                                page_icon(page, false),
                                page.name(),
                                self.book.active == i,
                            );
                            if let Some(color) = dot(page) {
                                ui.painter().circle_filled(
                                    b.right_bottom() - vec2(7., 7.),
                                    2.5,
                                    color,
                                );
                            }
                            if hit.clicked() {
                                self.open(i)
                            }
                        }
                    });
            },
        );
        self.footer(ui, s, 68., h, true);
    }
    pub(super) fn sidebar(&mut self, ui: &mut Ui, s: Skin, w: f32, h: f32) {
        if w < 226. {
            self.rail(ui, s, h);
            return;
        }
        // Preserve text contrast even over a black or white desktop.
        let s = Skin {
            muted: tint(s.muted, s.ink, if s.dark { 0.32 } else { 0.57 }),
            ..s
        };
        let p = ui.painter().clone();
        let x = 12.;
        let width = w - 24.;
        let trigger = r(x, 14., width - 40., 36.);
        let resp = ui.allocate_rect(trigger, Sense::click());
        if resp.hovered() {
            p.rect_filled(trigger, R_CONTROL, s.hover);
        }
        let badge = r(16., 18., 28., 28.);
        p.rect_filled(badge, R_INNER, s.accent.gamma_multiply(0.16));
        draw_icon(&p, badge.center(), Icon::Folder, s.accent, false);
        s.text(
            &p,
            r(53., 14., width - 110., 36.),
            tr("Пространство"),
            bold(13.5),
            s.ink,
        );
        draw_icon(
            &p,
            pos2(trigger.right() - 14., 32.),
            Icon::ChevDown,
            s.muted,
            false,
        );
        Popup::menu(&resp).show(|ui| {
            ui.set_width(216.);
            if journal::action(ui, s, "Открыть папку заметок", false) {
                let _ = std::process::Command::new("explorer.exe")
                    .arg(self.path.parent().unwrap())
                    .spawn();
                ui.close()
            }
            if journal::action(ui, s, "Создать резервную копию", false) {
                self.status = match backup::write(&self.book, &self.path) {
                    Ok(p) => format!("Сохранено в {p}"),
                    Err(e) => e.to_string(),
                };
                ui.close()
            }
        });
        if s.glyph(
            ui,
            r(w - 48., 14., 36., 36.),
            Icon::Sidebar,
            "Свернуть панель",
            false,
        )
        .clicked()
        {
            self.compact = true;
        }
        let results = !self.query.is_empty() && self.mode != 3;
        let w = if results { 308. } else { w };
        if results {
            let area = r(10., 54., w - 20., h - 66.);
            ui.interact(area, Id::new("search-backdrop"), Sense::click_and_drag());
            p.add(
                s.overlay_shadow()
                    .as_shape(area, CornerRadius::same(R_SHEET)),
            );
            p.rect_filled(area, R_SHEET, s.overlay());
            rim(
                &p,
                area,
                R_SHEET,
                alpha(0xffffff, if s.dark { 0.12 } else { 0.86 }),
            );
            draw_icon(&p, pos2(31., 82.), Icon::Search, s.accent, false);
            s.text(
                &p,
                r(46., 65., w - 102., 34.),
                "Поиск по хранилищу",
                bold(13.5),
                s.ink,
            );
            if s.glyph(
                ui,
                r(w - 48., 66., 32., 32.),
                Icon::CloseSm,
                "Закрыть поиск",
                false,
            )
            .clicked()
            {
                self.query.clear();
                ui.ctx().request_repaint();
            }
        }
        let search = if results {
            r(24., 105., w - 48., 36.)
        } else {
            r(x, 60., width - 84., 36.)
        };
        s.recess(&p, search);
        draw_icon(
            &p,
            search.left_center() + vec2(18., 0.),
            Icon::Search,
            s.icon,
            false,
        );
        let searching = !self.query.is_empty();
        let input = ui.place(
            r(
                search.left() + 33.,
                search.top() + 4.,
                search.width() - if self.query.is_empty() { 39. } else { 69. },
                28.,
            ),
            TextEdit::singleline(&mut self.query)
                .id(Id::new("workspace-search"))
                .hint_text(tr("Поиск"))
                .font(FontId::proportional(13.))
                .frame(false)
                .vertical_align(Align::Center),
        );
        if searching
            && s.glyph(
                ui,
                r(search.right() - 34., search.top() + 2., 32., 32.),
                Icon::CloseSm,
                "Очистить поиск",
                false,
            )
            .clicked()
        {
            self.query.clear();
            input.request_focus();
        }
        if !results && self.query.is_empty() && !input.has_focus() {
            p.text(
                pos2(search.right() - 10., 78.),
                Align2::RIGHT_CENTER,
                "Ctrl+P",
                FontId::proportional(11.),
                s.muted,
            );
        }
        if self.find {
            input.request_focus();
            self.find = false;
        }
        if !results {
            if s.glyph(
                ui,
                r(w - 90., 60., 36., 36.),
                Icon::Plus,
                "Новая страница   Ctrl+N",
                false,
            )
            .clicked()
            {
                self.create(false)
            }
            let more = s.glyph(
                ui,
                r(w - 48., 60., 36., 36.),
                Icon::More,
                "Способы создания",
                false,
            );
            Popup::menu(&more).show(|ui| {
                ui.set_width(215.);
                if journal::action(ui, s, "Новая вложенная страница", false) {
                    self.create(true);
                    ui.close()
                }
                if journal::action(ui, s, "Создать трекер задач", false) {
                    self.create(false);
                    self.book.pages[self.book.active].tracker = Some(tasks::Tracker::new(false));
                    self.edit = false;
                    ui.close()
                }
                if journal::action(ui, s, "Из шаблона", false) {
                    self.panel = Panel::Templates;
                    ui.close()
                }
                ui.label("Для импорта перетащите файл в окно.");
            });
            s.picker_strip(
                ui,
                r(x, 104., width, 36.),
                &["Все", "Избранное", "Недавние"],
                &mut self.mode,
            );
        }
        let tree = self
            .tree
            .take()
            .filter(|t| t.mode == self.mode && t.query == self.query)
            .unwrap_or_else(|| {
                Tree::build(
                    &self.book,
                    &mut self.index,
                    &self.query,
                    self.mode,
                    &self.folded,
                )
            });
        let listing = &tree.rows;
        let height = if tree.snippets.is_empty() { 36. } else { 74. };
        if self.mode != 3
            && !self.query.is_empty()
            && input.lost_focus()
            && ui.input(|v| v.key_pressed(Key::Enter))
            && let Some(&(id, _, _)) = listing.first()
        {
            self.query.clear();
            self.open(id);
            return;
        }
        let searching = results;
        if results {
            p.text(
                pos2(x + 12., h - 34.),
                Align2::LEFT_CENTER,
                "Enter   Открыть     Esc   Закрыть",
                FontId::proportional(11.),
                s.muted,
            );
        }
        let mut relocation = None;
        let mut invalidate = false;
        let top = if self.mode == 3 {
            s.text(
                &p,
                r(x + 10., 153., w - 38., 30.),
                "Корзина · нажмите для возврата",
                FontId::proportional(13.),
                s.muted,
            );
            186.
        } else {
            148.
        };
        ui.scope_builder(
            UiBuilder::new().max_rect(if searching {
                r(22., top + 6., w - 44., h - top - 66.)
            } else {
                r(x, top, width, h - top - 64.)
            }),
            |ui| {
                if listing.is_empty() {
                    ui.label(crate::locale::tr("Ничего не найдено"));
                }
                let gap = if results { 10. } else { 3. };
                ui.spacing_mut().item_spacing.y = gap;
                let salt = ("pages", self.mode, results);
                let mut scroll = ScrollArea::vertical().id_salt(salt).auto_shrink(false);
                if input.changed() {
                    scroll = scroll.vertical_scroll_offset(0.);
                } else if self.reveal {
                    self.reveal = false;
                    if let Some(row) = listing.iter().position(|&(i, _, _)| i == self.book.active) {
                        let y = row as f32 * (height + gap);
                        let old = egui_scroll(ui, salt);
                        let view_height = ui.available_height();
                        scroll = scroll.vertical_scroll_offset(
                            old.clamp((y + height - view_height).max(0.), y),
                        );
                    }
                }
                scroll.show_rows(ui, height, listing.len(), |ui, range| {
                    for j in range {
                        let (i, d, branch) = listing[j];
                        let (b, resp) = ui.allocate_exact_size(
                            vec2(ui.available_width(), height),
                            Sense::click_and_drag(),
                        );
                        let b = b.shrink2(vec2(1., 0.));
                        let active = i == self.book.active && self.panel != Panel::Settings;
                        let painter = ui.painter();
                        if self.mode == 0 && self.query.is_empty() {
                            resp.dnd_set_drag_payload(i);
                            if resp
                                .dnd_hover_payload::<usize>()
                                .is_some_and(|source| *source != i)
                            {
                                let y = ui.input(|v| v.pointer.hover_pos()).unwrap_or_default().y
                                    - b.center().y;
                                let side = if y.abs() < 9. {
                                    0
                                } else if y < 0. {
                                    -1
                                } else {
                                    1
                                };
                                if side == 0 {
                                    painter.rect_filled(b, R_CONTROL, s.active);
                                } else {
                                    painter.hline(
                                        b.x_range(),
                                        if side < 0 { b.top() } else { b.bottom() },
                                        (2., s.accent),
                                    );
                                }
                                if let Some(source) = resp.dnd_release_payload::<usize>() {
                                    relocation = Some((*source, i, side));
                                }
                            }
                        }
                        if results {
                            painter.rect_filled(
                                b,
                                R_CONTROL,
                                if resp.hovered() { s.active } else { s.plate },
                            );
                        } else if active {
                            shadow(
                                painter,
                                b,
                                R_CONTROL,
                                [0, 4],
                                14,
                                alpha(0x16100a, if s.dark { 0.09 } else { 0.035 }),
                            );
                            painter.rect_filled(b, R_CONTROL, s.active);
                            rim(
                                painter,
                                b,
                                R_CONTROL,
                                alpha(0xffffff, if s.dark { 0.09 } else { 0.4 }),
                            );
                        } else if resp.hovered() {
                            painter.rect_filled(b, R_CONTROL, s.hover);
                        }
                        let page = &self.book.pages[i];
                        let dx = if results {
                            b.left() + 18.
                        } else {
                            b.left() + 38. + (d.min(4) * 12) as f32
                        };
                        if branch && !results {
                            let arrow = r(dx - 36., b.top(), 18., 36.);
                            let expanded = !self.folded.contains(&i);
                            draw_icon(
                                painter,
                                arrow.center(),
                                if expanded {
                                    Icon::ChevDown
                                } else {
                                    Icon::ChevRight
                                },
                                s.icon,
                                false,
                            );
                            if ui
                                .interact(
                                    arrow,
                                    ui.make_persistent_id(("expand", i)),
                                    Sense::click(),
                                )
                                .on_hover_text(if expanded {
                                    "Свернуть"
                                } else {
                                    "Развернуть"
                                })
                                .clicked()
                            {
                                if expanded {
                                    self.folded.insert(i);
                                } else {
                                    self.folded.remove(&i);
                                }
                                invalidate = true;
                                continue;
                            }
                        }
                        let add = !results
                            && self.mode != 3
                            && resp.hovered()
                            && resp.hover_pos().is_some_and(|p| (p.x - dx).abs() < 10.);
                        draw_icon(
                            painter,
                            pos2(dx, b.top() + 18.),
                            if add {
                                Icon::Plus
                            } else {
                                page_icon(page, branch)
                            },
                            if active || results { s.accent } else { s.icon },
                            false,
                        );
                        if !results && let Some(c) = dot(page) {
                            painter.circle_filled(pos2(b.right() - 10., b.top() + 18.), 3.5, c);
                        }
                        if add && resp.clicked() {
                            self.open(i);
                            self.create(true);
                            invalidate = true;
                            continue;
                        }
                        s.text(
                            painter,
                            r(dx + 18., b.top(), b.right() - dx - 36., 36.),
                            page.name(),
                            if active {
                                bold(13.)
                            } else {
                                FontId::proportional(13.)
                            },
                            if active { s.ink } else { s.muted },
                        );
                        if let Some(snippet) = tree.snippets.get(&i) {
                            let mut job = text::LayoutJob::default();
                            job.wrap.max_width = b.width() - 22.;
                            job.wrap.max_rows = 2;
                            let clean = snippet.replace("**", "");
                            for (n, part) in clean.split(['\u{1}', '\u{2}']).enumerate() {
                                job.append(
                                    part,
                                    0.,
                                    TextFormat::simple(
                                        if n % 2 == 1 {
                                            medium(12.)
                                        } else {
                                            FontId::proportional(12.)
                                        },
                                        if n % 2 == 1 { s.ink } else { s.muted },
                                    ),
                                );
                            }
                            let lines = painter.layout_job(job);
                            painter.galley(b.left_top() + vec2(11., 31.), lines, s.muted);
                        }
                        if resp
                            .on_hover_text(page.name())
                            .on_hover_cursor(CursorIcon::PointingHand)
                            .clicked()
                        {
                            if self.mode == 3 {
                                self.book.pages[i].deleted = false;
                                relations::refresh(&mut self.book.pages);
                                self.mode = 0
                            }
                            invalidate = true;
                            if searching {
                                self.query.clear();
                            }
                            self.open(i)
                        }
                    }
                });
            },
        );
        if let Some((source, target, side)) = relocation
            && self.book.relocate(source, target, side)
        {
            invalidate = true;
            self.folded.remove(&target);
            self.change()
        }
        if !invalidate {
            self.tree = Some(tree)
        }

        if !results {
            self.footer(ui, s, w, h, false);
        }
    }
}
