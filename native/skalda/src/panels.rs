use super::*;
pub const COVERS: [&str; 4] = [
    "Без обложки",
    "Горные хребты",
    "Северное сияние",
    "Песчаные дюны",
];
pub fn chip(ui: &mut Ui, label: &str, c: Color32) {
    let font = medium(12.);
    let w = ui
        .painter()
        .layout_no_wrap(label.to_string(), font.clone(), c)
        .size()
        .x
        + 20.;
    let (b, _) = ui.allocate_exact_size(vec2(w, 24.), Sense::hover());
    ui.painter().rect_filled(b, R_INNER, c.gamma_multiply(0.13));
    ui.painter()
        .text(b.center(), Align2::CENTER_CENTER, label, font, c);
}
fn setting_card(ui: &mut Ui, s: Skin, content: impl FnOnce(&mut Ui)) {
    Frame::NONE
        .fill(s.plate)
        .corner_radius(R_CONTROL)
        .inner_margin(Margin::symmetric(16, 14))
        .show(ui, |ui| {
            ui.set_min_width(ui.available_width());
            content(ui);
        });
}
impl Client {
    pub(super) fn appearance(&mut self, ui: &mut Ui, s: Skin) {
        let id = self.book.active;
        let page = &self.book.pages[id];
        let mut cover = page.cover;
        let mut emoji = page.emoji;
        let mut bg = page.background;
        let mut reset = false;
        ui.spacing_mut().item_spacing = vec2(8., 8.);
        journal::segments(
            ui,
            s,
            &["Обложка", "Бумага", "Значок"],
            &mut self.appearance_section,
        );
        if self.appearance_section == 0 {
            for row in [[1, 2], [3, 0]] {
                ui.horizontal(|ui| {
                    for i in row {
                        let (b, hit) = ui.allocate_exact_size(vec2(133., 52.), Sense::click());
                        let p = ui.painter();
                        s.shade(p, b, R_CONTROL, 6);
                        if i != 0 {
                            let (tex, _) = self.materials.covers[i - 1 + 3 * usize::from(s.dark)]
                                .get_or_insert_with(|| landscape::landscape(ui.ctx(), i, s.dark));
                            p.add(
                                epaint::RectShape::filled(b, R_CONTROL, Color32::WHITE)
                                    .with_texture(tex.id(), r(0., 0., 1., 1.)),
                            );
                            p.rect_filled(
                                b,
                                R_CONTROL,
                                alpha(0, if hit.hovered() { 0.06 } else { 0.25 }),
                            );
                        } else {
                            s.plate_surface(p, b, false);
                        }
                        p.text(
                            b.center(),
                            Align2::CENTER_CENTER,
                            COVERS[i],
                            medium(11.5),
                            if i == 0 { s.ink } else { Color32::WHITE },
                        );
                        if (cover == i && page.photo.is_none()) || hit.has_focus() {
                            p.rect_stroke(
                                b.expand(1.),
                                R_CONTROL,
                                (1.5, s.accent),
                                StrokeKind::Outside,
                            );
                        }
                        if hit.clicked() {
                            cover = i;
                            reset = true
                        }
                    }
                });
            }
            ui.label(
                RichText::new(tr("Перетащите сюда изображение для своей обложки."))
                    .color(s.muted)
                    .size(12.),
            );
        } else if self.appearance_section == 1 {
            for row in 0..4 {
                ui.horizontal(|ui| {
                    for (i, &(name, light, dark, _)) in
                        PAPERS.iter().enumerate().skip(row * 3).take(3)
                    {
                        let (b, hit) = ui.allocate_exact_size(vec2(86., 46.), Sense::click());
                        let p = ui.painter();
                        s.shade(p, b, R_CONTROL, 6);
                        let tone = if i == 0 {
                            s.paper
                        } else {
                            col(if s.dark { dark } else { light })
                        };
                        p.rect_filled(b, R_CONTROL, tone);
                        if bg == i || hit.has_focus() {
                            p.rect_stroke(b, R_CONTROL, (1.5, s.accent), StrokeKind::Inside);
                        }
                        if hit.hovered() {
                            p.rect_filled(b, R_CONTROL, s.hover);
                        }
                        let label = if i == 0 { "Обычная" } else { name };
                        p.text(b.center(), Align2::CENTER_CENTER, label, medium(12.), s.ink);
                        if hit.on_hover_text(name).clicked() {
                            bg = i;
                        }
                    }
                });
            }
        } else {
            for row in ["👋🌿📋🌸📁💡🚀⭐", "📚🎯🎨📝📅🏡❤️"] {
                ui.horizontal(|ui| {
                    ui.spacing_mut().item_spacing.x = 2.;
                    for c in row.chars().filter(|c| *c != '\u{fe0f}') {
                        let (b, hit) = ui.allocate_exact_size(vec2(32., 32.), Sense::click());
                        if emoji == Some(c) || hit.hovered() {
                            ui.painter().rect_filled(b, R_INNER, s.active);
                        }
                        emoji::paint(ui.painter(), b.shrink(5.), c, s);
                        if hit.clicked() {
                            emoji = Some(c)
                        }
                    }
                    if row.starts_with('📚') {
                        let b = Rect::from_min_size(ui.cursor().min, Vec2::splat(32.));
                        if s.glyph(ui, b, Icon::CloseSm, "Убрать значок", emoji.is_none())
                            .clicked()
                        {
                            emoji = None
                        }
                    }
                });
            }
        }
        if emoji != page.emoji
            || bg != page.background
            || cover != page.cover
            || reset && page.photo.is_some()
        {
            let page = &mut self.book.pages[id];
            page.checkpoint(journal::Revision::from(page));
            page.background = bg;
            page.emoji = emoji;
            page.cover = cover;
            if reset {
                page.photo = None;
            }
            self.change();
        }
    }
    pub(super) fn preferences(&mut self, ui: &mut Ui, s: Skin, sheet: Rect) {
        let width = (sheet.width() - 72.).min(840.);
        let area = r(
            sheet.center().x - width * 0.5 + 6.,
            sheet.top() + 20.,
            width,
            sheet.height() - 48.,
        );
        ui.scope_builder(UiBuilder::new().max_rect(area), |ui| {
            ScrollArea::vertical()
                .id_salt("preferences")
                .show(ui, |ui| self.preference_cards(ui, s, area, width));
        });
    }
    fn preference_cards(&mut self, ui: &mut Ui, s: Skin, area: Rect, width: f32) {
        let ctx = ui.ctx().clone();
        ui.set_width(width - 12.);
        ui.spacing_mut().item_spacing.y = 10.;
        ui.horizontal(|ui| {
            ui.label(RichText::new(tr("Настройки")).font(bold(30.)));
            let b = r(area.right() - 46., ui.cursor().min.y, 32., 32.);
            if s.glyph(ui, b, Icon::Close, "Закрыть настройки", false)
                .clicked()
            {
                self.panel = Panel::None
            }
        });
        ui.label(RichText::new("Здесь можно изменить вид окна и страниц, выбрать язык и сохранить резервную копию.").size(14.).color(s.muted));
        ui.add_space(if width > 740. { 25. } else { 6. });

        let mut dark = if self.book.system_theme {
            2
        } else {
            usize::from(s.dark)
        };
        let current = if self.book.matte {
            2
        } else {
            usize::from(self.book.mica)
        };
        let mut backdrop = current;
        for (i, (ic, title, labels, value)) in [
            (
                Icon::Palette,
                "Тема",
                &["Светлая", "Тёмная", "Система"][..],
                &mut dark,
            ),
            (
                Icon::Templates,
                "Фон окна",
                &["Стекло", "Mica", "Матовый"][..],
                &mut backdrop,
            ),
        ]
        .into_iter()
        .enumerate()
        {
            setting_card(ui, s, |ui| {
                let detail = ui.available_width() > 580.;
                let b = ui
                    .allocate_space(vec2(
                        ui.available_width(),
                        if detail {
                            if i == 0 { 53. } else { 37. }
                        } else {
                            36.
                        },
                    ))
                    .1;
                let icon = r(b.left(), b.center().y - 17., 34., 34.);
                s.plate_surface(ui.painter(), icon, false);
                draw_icon(ui.painter(), icon.center(), ic, s.icon, false);
                ui.painter().text(
                    b.left_center() + vec2(48., if detail { -10. } else { 0. }),
                    Align2::LEFT_CENTER,
                    if detail && i == 0 {
                        "Тема приложения"
                    } else {
                        title
                    },
                    bold(14.),
                    s.ink,
                );
                if detail {
                    s.text(
                        ui.painter(),
                        r(b.left() + 48., b.center().y + 1., b.width() - 298., 20.),
                        if title == "Тема" {
                            "Системная тема меняется вместе с Windows."
                        } else {
                            match current {
                                0 => "Стекло размывает содержимое за окном.",
                                1 => "Mica подбирает оттенок по обоям рабочего стола.",
                                _ => "Однотонный фон без прозрачности.",
                            }
                        },
                        FontId::proportional(12.5),
                        s.muted,
                    );
                }
                s.picker_strip(
                    ui,
                    r(b.right() - 216., b.center().y - 18., 216., 36.),
                    labels,
                    value,
                );
            });

            let (label, on) = if i == 0 {
                ("Фактура хлопковой бумаги", !self.book.smooth_paper)
            } else {
                (tr("Во всю ширину"), self.book.wide)
            };
            setting_card(ui, s, |ui| {
                let (b, mut hit) =
                    ui.allocate_exact_size(vec2(ui.available_width(), 37.), Sense::click());
                let p = ui.painter();
                s.plate_surface(p, r(b.left(), b.center().y - 17., 34., 34.), false);
                draw_icon(
                    p,
                    b.left_center() + vec2(17., 0.),
                    if i == 0 { Icon::Doc } else { Icon::Max },
                    s.icon,
                    false,
                );
                p.text(
                    b.left_center() + vec2(48., if b.width() > 520. { -9. } else { 0. }),
                    Align2::LEFT_CENTER,
                    label,
                    bold(14.),
                    s.ink,
                );
                if b.width() > 520. {
                    s.text(
                        p,
                        r(b.left() + 48., b.center().y, b.width() - 106., 20.),
                        if i == 0 {
                            "Лёгкое зерно на фоне страницы."
                        } else {
                            "Использовать всю ширину страницы для текста и таблиц."
                        },
                        FontId::proportional(12.5),
                        s.muted,
                    );
                }
                let t = fade(ui.ctx(), hit.id.with("setting"), on, 0.18);
                let track = r(b.right() - 42., b.center().y - 11., 42., 22.);
                if on {
                    shadow(p, track, R_SHEET, [0, 3], 9, s.accent.gamma_multiply(0.26));
                }
                p.rect_filled(track, R_SHEET, tint(s.well, s.accent, t));
                p.circle_filled(
                    track.left_center() + vec2(11. + 20. * t, 0.),
                    8.,
                    tint(s.muted, s.on_accent, t),
                );
                if hit.has_focus() {
                    p.rect_stroke(
                        track.expand(2.),
                        R_SHEET,
                        (1.5, s.accent),
                        StrokeKind::Inside,
                    );
                }
                hit.widget_info(|| WidgetInfo::selected(WidgetType::Checkbox, true, on, label));
                if hit.clicked() {
                    if i == 0 {
                        self.book.smooth_paper = on
                    } else {
                        self.book.wide = !on
                    }
                    self.change();
                    hit.mark_changed();
                }
            });
        }
        let system = dark == 2;
        let new_dark = if system { s.dark } else { dark == 1 };
        if (system, new_dark, backdrop) != (self.book.system_theme, self.book.dark, current) {
            self.book.system_theme = system;
            self.book.dark = new_dark;
            self.book.matte = backdrop == 2;
            self.book.mica = backdrop == 1;
            self.change();
            ctx.request_repaint();
        }
        setting_card(ui, s, |ui| {
            let palette = |ui: &mut Ui, client: &mut Client| {
                ui.label(RichText::new(tr("Акцентный цвет")).font(bold(14.)));
                ui.horizontal_wrapped(|ui| {
                    ui.spacing_mut().item_spacing.x = 6.;
                    for (i, label) in ACCENTS.iter().enumerate() {
                        let theme = Skin::new(s.dark, i);
                        let (b, hit) = ui.allocate_exact_size(vec2(37., 36.), Sense::click());
                        ui.painter().circle_filled(
                            b.center(),
                            15.,
                            if hit.hovered() {
                                theme.accent_hover
                            } else {
                                theme.accent
                            },
                        );
                        if i == client.book.accent {
                            draw_icon(
                                ui.painter(),
                                b.center(),
                                Icon::Check,
                                theme.on_accent,
                                false,
                            );
                        }
                        if hit.on_hover_text(*label).clicked() {
                            client.book.accent = i;
                            client.change()
                        }
                    }
                });
            };
            let language = |ui: &mut Ui, client: &mut Client| {
                ui.label(RichText::new(tr("Язык интерфейса")).font(bold(14.)));
                relations::controls(ui, s);
                let old = client.book.language;
                ComboBox::from_id_salt("language")
                    .width(ui.available_width().min(300.))
                    .height(260.)
                    .selected_text(locale::visual(locale::NAMES[old]))
                    .show_ui(ui, |ui| {
                        for (i, name) in locale::NAMES.iter().enumerate() {
                            ui.selectable_value(&mut client.book.language, i, locale::visual(name));
                        }
                    });
                if old != client.book.language {
                    client.change();
                    ctx.request_repaint();
                }
            };
            if ui.available_width() >= 702. {
                ui.columns(2, |cols| {
                    palette(&mut cols[0], self);
                    language(&mut cols[1], self);
                });
            } else {
                palette(ui, self);
                language(ui, self);
            }
        });
        ui.label(RichText::new(crate::locale::tr("Хранилище")).font(bold(15.)));
        ui.horizontal(|ui| {
            let origin = ui.cursor().min;
            let b = Rect::from_min_size(origin, vec2(215., 36.));
            if primary(ui, s, b, "Создать резервную копию") {
                self.status = match backup::write(&self.book, &self.path) {
                    Ok(p) => format!("Сохранено в {p}"),
                    Err(e) => e.to_string(),
                }
            }
            let b = Rect::from_min_size(origin + vec2(225., 0.), vec2(184., 36.));
            s.raised(ui.painter(), b, s.plate);
            if s.button(ui, b, "Открыть папку копий", "Открыть папку копий", false)
            {
                let dir = self.path.parent().unwrap().join("Backups");
                let _ = std::fs::create_dir_all(&dir);
                let _ = std::process::Command::new("explorer.exe").arg(dir).spawn();
            }
        });
        ui.label(RichText::new(crate::locale::tr("Перетащите архив копии в окно, чтобы открыть его отдельно. Для импорта перетащите базу Skalda, таблицу или текстовый файл.")).size(13.).color(s.muted));
    }
}

pub fn heading(ui: &mut Ui, s: Skin, ic: Icon, label: &str) -> bool {
    let b = Rect::from_min_size(ui.next_widget_position(), vec2(ui.available_width(), 32.));
    draw_icon(
        ui.painter(),
        b.left_center() + vec2(8., 0.),
        ic,
        s.accent,
        false,
    );
    s.text(
        ui.painter(),
        r(b.left() + 23., b.top(), b.width() - 58., 32.),
        label,
        bold(14.),
        s.ink,
    );
    let close = s
        .glyph(
            ui,
            r(b.right() - 32., b.top(), 32., 32.),
            Icon::CloseSm,
            "Закрыть",
            false,
        )
        .clicked();
    ui.add_space(6.);
    close
}
pub fn primary(ui: &mut Ui, s: Skin, b: Rect, label: &str) -> bool {
    let hit = ui
        .allocate_rect(b, Sense::click())
        .on_hover_cursor(CursorIcon::PointingHand);
    let p = ui.painter();
    shadow(p, b, R_CONTROL, [0, 3], 8, s.accent.gamma_multiply(0.25));
    p.rect_filled(
        b,
        R_CONTROL,
        if hit.hovered() {
            s.accent_hover
        } else {
            s.accent
        },
    );
    rim(p, b, R_CONTROL, alpha(0xffffff, 0.22));
    p.text(
        b.center(),
        Align2::CENTER_CENTER,
        label,
        bold(13.),
        s.on_accent,
    );
    if hit.has_focus() {
        p.rect_stroke(
            b.shrink(2.),
            R_INNER,
            (1.5, s.on_accent),
            StrokeKind::Inside,
        );
    }
    hit.clicked()
}
