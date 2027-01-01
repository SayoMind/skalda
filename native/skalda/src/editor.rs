use crate::skin::*;
use eframe::egui::*;
use pulldown_cmark::{Event as Md, Options, Parser, Tag, TagEnd};

const COMMANDS: [(&str, &str); 14] = [
    ("Заголовок", "## "),
    ("Список", "- "),
    ("Задача", "- [ ] "),
    ("Цитата", "> "),
    ("Нумерация", "1. "),
    ("Заметка", "! "),
    ("Переключатель", ">> "),
    ("Разделитель", "---\n"),
    ("Код", "\x60\x60\x60\n\n\x60\x60\x60"),
    ("Таблица", "| Имя | Значение |\n| --- | --- |\n|   |   |"),
    ("Ссылка", "[[]]"),
    ("Формула", "$$  $$"),
    ("Колонки", "::: Слева || Справа"),
    ("Содержание", "[toc]"),
];
fn offset(text: &str, c: usize) -> usize {
    text.char_indices().nth(c).map_or(text.len(), |(i, _)| i)
}
fn insert(ctx: &Context, key: Id, body: &mut String, prefix: &str, slash: bool) {
    let mut state = TextEdit::load_state(ctx, key).unwrap_or_default();
    let pos = state
        .cursor
        .char_range()
        .map(|range| range.primary.index)
        .unwrap_or_else(|| body.chars().count());
    let byte = offset(body, pos);
    let start = body[..byte].rfind('\n').map_or(0, |i| i + 1);
    let end = if slash { byte } else { start };
    let template =
        prefix.starts_with("\x60\x60") || prefix.starts_with('|') || prefix.starts_with("---");
    let mut value = prefix.to_string();
    if template && !body[end..].starts_with('\n') && end < body.len() {
        value.push('\n')
    }
    body.replace_range(start..end, &value);
    let next = if prefix == "[[]]" {
        start + 2
    } else if prefix.starts_with("\x60\x60") {
        start + 4
    } else if slash {
        start + prefix.len()
    } else {
        byte + value.len()
    };
    place_cursor(ctx, key, &mut state, body[..next].chars().count())
}
fn place_cursor(ctx: &Context, key: Id, state: &mut text_edit::TextEditState, n: usize) {
    state
        .cursor
        .set_char_range(Some(text::CCursorRange::one(text::CCursor::new(n))));
    state.clone().store(ctx, key);
    ctx.memory_mut(|m| m.request_focus(key));
}
fn mark(ctx: &Context, key: Id, body: &mut String, mark: &str) -> bool {
    let mut state = TextEdit::load_state(ctx, key).unwrap_or_default();
    let Some(range) = state.cursor.char_range() else {
        return false;
    };
    let [l, h] = range.sorted_cursors();
    let (a, b) = (offset(body, l.index), offset(body, h.index));
    let next = if body[..a].ends_with(mark) && body[b..].starts_with(mark) {
        body.replace_range(b..b + mark.len(), "");
        body.replace_range(a - mark.len()..a, "");
        h.index - mark.len()
    } else {
        body.insert_str(b, mark);
        body.insert_str(a, mark);
        h.index + if a == b { mark.len() } else { mark.len() * 2 }
    };
    place_cursor(ctx, key, &mut state, next);
    true
}
pub fn selected(ctx: &Context, id: usize, text: &str) -> String {
    TextEdit::load_state(ctx, Id::new(("body", id)))
        .and_then(|state| state.cursor.char_range())
        .map(|range| {
            let [l, h] = range.sorted_cursors();
            text[offset(text, l.index)..offset(text, h.index)]
                .chars()
                .take(400)
                .collect()
        })
        .unwrap_or_default()
}
pub fn history(ctx: &Context, id: usize, body: &mut String, redo: bool) -> bool {
    let key = Id::new(("body", id));
    let Some(mut state) = TextEdit::load_state(ctx, key) else {
        return false;
    };
    let Some(cursor) = state.cursor.char_range() else {
        return false;
    };
    let current = (cursor, std::mem::take(body));
    let mut undo = state.undoer();
    let next = if redo {
        undo.redo(&current)
    } else {
        undo.undo(&current)
    };
    let Some((cursor, text)) = next else {
        *body = current.1;
        return false;
    };
    body.clone_from(text);
    state.cursor.set_char_range(Some(*cursor));
    state.set_undoer(undo);
    state.store(ctx, key);
    ctx.memory_mut(|m| m.request_focus(key));
    true
}
pub fn edit(ui: &mut Ui, s: Skin, id: usize, body: &mut String, menu: &mut bool) -> bool {
    let key = Id::new(("body", id));
    let mut changed = false;
    let at = ui.next_widget_position();
    let w = ui.available_width();
    let base = if w >= 510. { 315. } else { 282. };
    let slot = base / 4.;
    s.raised(ui.painter(), r(at.x, at.y, base, 34.), s.plate);
    for (i, (label, prefix)) in COMMANDS.iter().take(4).enumerate() {
        if s.button(
            ui,
            r(at.x + i as f32 * slot, at.y, slot, 34.),
            if i == 0 && slot < 76. {
                "Загол."
            } else {
                label
            },
            label,
            false,
        ) {
            insert(ui.ctx(), key, body, prefix, false);
            changed = true;
        }
    }
    let start = at.x + base + 10.;
    s.raised(ui.painter(), r(start, at.y, 175., 34.), s.plate);
    for (i, (label, symbol)) in [
        ("Ж", "**"),
        ("К", "*"),
        ("S", "~~"),
        ("<>", "\x60"),
        ("+", ""),
    ]
    .iter()
    .enumerate()
    {
        if s.button(
            ui,
            r(start + 35. * i as f32, at.y, 35., 34.),
            label,
            [
                "Полужирный",
                "Курсив",
                "Зачёркнутый",
                "Код",
                "Вставить блок",
            ][i],
            i == 4 && *menu,
        ) {
            if i == 4 {
                *menu = !*menu
            } else {
                changed |= mark(ui.ctx(), key, body, symbol)
            }
        }
    }
    for (k, marker) in [(Key::B, "**"), (Key::I, "*")] {
        if ui.memory(|m| m.has_focus(key)) && ui.input_mut(|i| i.consume_key(Modifiers::CTRL, k)) {
            changed |= mark(ui.ctx(), key, body, marker)
        }
    }
    ui.add_space(12.);
    let output = TextEdit::multiline(body)
        .frame(false)
        .id(key)
        .font(FontId::proportional(15.))
        .text_color(s.ink)
        .desired_width(f32::INFINITY)
        .desired_rows(12)
        .hint_text(crate::locale::tr(
            "Начните писать или введите / для выбора блока",
        ))
        .show(ui);
    changed |= output.response.changed();
    let cursor = output
        .cursor_range
        .map(|r| offset(body, r.primary.index))
        .unwrap_or_default();
    let line = body[..cursor].rsplit('\n').next().unwrap_or_default();
    let slash = line.starts_with('/') && line.len() < 48;
    if output.response.changed() {
        *menu = slash
    }
    let filter = if slash {
        line[1..].to_lowercase()
    } else {
        String::new()
    };
    if *menu {
        let rect = ui.ctx().content_rect();
        let mut chosen = None;
        Window::new(crate::locale::tr("Вставить блок"))
            .id(Id::new("insert-menu"))
            .fixed_pos(pos2(
                at.x.min(rect.right() - 346.),
                (at.y + 43.).min(rect.bottom() - 355.).max(8.),
            ))
            .resizable(false)
            .collapsible(false)
            .fade_in(crate::skin::duration(0.18) > 0.)
            .frame(
                Frame::window(ui.style())
                    .fill(s.overlay())
                    .inner_margin(12)
                    .stroke(Stroke::NONE)
                    .corner_radius(10),
            )
            .show(ui.ctx(), |ui| {
                ui.set_width(302.);
                ScrollArea::vertical().max_height(302.).show(ui, |ui| {
                    let start = ui.next_widget_position();
                    let mut count = 0;
                    for (label, prefix) in COMMANDS {
                        if !crate::locale::tr(label).to_lowercase().contains(&filter) {
                            continue;
                        }
                        let b = r(
                            start.x + (count % 2) as f32 * 154.,
                            start.y + (count / 2) as f32 * 39.,
                            148.,
                            34.,
                        );
                        count += 1;
                        s.raised(ui.painter(), b, s.plate);
                        if s.button(ui, b, label, label, false) {
                            chosen = Some(prefix)
                        }
                    }
                });
            });
        if let Some(prefix) = chosen {
            insert(ui.ctx(), key, body, prefix, slash);
            changed = true;
            *menu = false
        }
    }
    changed
}

pub fn inline(src: &str, s: Skin) -> text::LayoutJob {
    let mut job = text::LayoutJob::default();
    let (mut strong, mut ital, mut strike, mut link) = (false, false, false, false);
    for e in Parser::new_ext(src, Options::ENABLE_STRIKETHROUGH) {
        let is_code = matches!(e, Md::Code(_));
        match e {
            Md::Start(Tag::Strong) => strong = true,
            Md::End(TagEnd::Strong) => strong = false,
            Md::Start(Tag::Emphasis) => ital = true,
            Md::End(TagEnd::Emphasis) => ital = false,
            Md::Start(Tag::Strikethrough) => strike = true,
            Md::End(TagEnd::Strikethrough) => strike = false,
            Md::Start(Tag::Link { .. }) => link = true,
            Md::End(TagEnd::Link) => link = false,
            Md::Text(t) | Md::Code(t) | Md::Html(t) | Md::InlineHtml(t) => job.append(
                &t,
                0.,
                TextFormat {
                    line_height: Some(24.),
                    font_id: if is_code {
                        FontId::monospace(15.)
                    } else if strong {
                        bold(15.)
                    } else {
                        FontId::proportional(15.)
                    },
                    color: if link { s.accent } else { s.ink },
                    italics: ital,
                    background: if is_code {
                        s.well
                    } else {
                        Color32::TRANSPARENT
                    },
                    strikethrough: if strike {
                        Stroke::new(1_f32, s.ink)
                    } else {
                        Stroke::NONE
                    },
                    ..Default::default()
                },
            ),
            _ => {}
        }
    }
    if job.text.is_empty() {
        job.append(
            src,
            0.,
            TextFormat::simple(FontId::proportional(15.), s.ink),
        )
    }
    job
}
pub fn links(text: &str) -> impl Iterator<Item = &str> {
    text.split("[[")
        .skip(1)
        .filter_map(|s| s.split_once("]]").map(|p| p.0.trim()))
        .filter(|t| !t.is_empty())
}
pub enum Click {
    Run(String, String),
    Toggle(usize),
    Link(String),
}
pub fn preview(
    ui: &mut Ui,
    s: Skin,
    src: &str,
    id: usize,
    edit: &mut bool,
    go: &mut Option<Click>,
) {
    let mut lines = src.lines().enumerate().peekable();
    while let Some((i, line)) = lines.next() {
        if line.is_empty() {
            ui.add_space(9.);
            continue;
        }
        if let Some(lang) = line.strip_prefix("\x60\x60\x60") {
            let mut code = String::new();
            for (_, l) in lines.by_ref() {
                if l.starts_with("\x60\x60\x60") {
                    break;
                }
                code.push_str(l);
                code.push('\n');
            }
            crate::journal::card(ui, s, |ui| {
                let bar = ui.allocate_space(vec2(ui.available_width(), 34.)).1;
                s.text(
                    ui.painter(),
                    r(bar.left(), bar.top(), bar.width() - 246., 34.),
                    if lang.is_empty() { "Код" } else { lang },
                    bold(14.),
                    s.muted,
                );
                let copy = r(bar.right() - 114., bar.top(), 114., 34.);
                s.raised(ui.painter(), copy, s.paper);
                if s.button(ui, copy, "Копировать", "Скопировать код", false)
                {
                    ui.ctx().copy_text(code.clone())
                }
                if crate::runner::Runner::supports(lang)
                    && s.button(
                        ui,
                        r(copy.left() - 116., bar.top(), 110., 34.),
                        "Выполнить",
                        "Проверить и запустить",
                        true,
                    )
                {
                    *go = Some(Click::Run(lang.into(), code.clone()))
                }
                ui.add_space(8.);
                ui.add(Label::new(RichText::new(&code).monospace().size(14.)).wrap());
            });
            continue;
        }
        if line.starts_with('|') && line.ends_with('|') {
            let mut rows = vec![line];
            while let Some((_, l)) = lines.next_if(|(_, l)| l.starts_with('|') && l.ends_with('|'))
            {
                rows.push(l)
            }
            ScrollArea::horizontal()
                .id_salt(("table", id, i))
                .show(ui, |ui| {
                    Grid::new(("cells", id, i))
                        .striped(true)
                        .min_col_width(132.)
                        .spacing([14., 8.])
                        .show(ui, |ui| {
                            for (j, row) in rows.iter().enumerate() {
                                if j == 1 && row.chars().all(|c| " |:-".contains(c)) {
                                    continue;
                                }
                                for cell in row.trim_matches('|').split('|') {
                                    ui.label(RichText::new(cell.trim()).font(if j == 0 {
                                        bold(15.)
                                    } else {
                                        FontId::proportional(15.)
                                    }));
                                }
                                ui.end_row();
                            }
                        });
                });
            ui.add_space(10.);
            continue;
        }
        if let Some(t) = line.strip_prefix(">> ") {
            let mut children = vec![];
            while let Some((_, l)) = lines.next_if(|(_, l)| l.starts_with("  ")) {
                children.push(l.trim_start())
            }
            CollapsingHeader::new(t).id_salt((id, i)).show(ui, |ui| {
                for child in children {
                    ui.label(inline(child, s));
                }
            });
            continue;
        }
        if let Some(t) = line.strip_prefix("! ") {
            crate::journal::card(ui, s, |ui| {
                ui.label(inline(t, s));
            });
            continue;
        }
        if let Some(t) = line.strip_prefix("> ") {
            let frame = Frame::NONE
                .inner_margin(Margin {
                    left: 44,
                    right: 14,
                    top: 14,
                    bottom: 14,
                })
                .corner_radius(R_CONTROL)
                .fill(s.accent.gamma_multiply(if s.dark { 0.12 } else { 0.08 }))
                .show(ui, |ui| {
                    ui.set_min_width(ui.available_width());
                    ui.label(inline(t, s));
                });
            let b = frame.response.rect;
            crate::icons::draw_icon(
                ui.painter(),
                b.left_top() + vec2(22., 25.),
                crate::icons::Icon::Bulb,
                s.accent,
                false,
            );
            ui.painter()
                .rect_filled(r(b.left(), b.top(), 3., b.height()), 0, s.accent);
            continue;
        }
        if line == "---" {
            ui.separator();
            continue;
        }
        let mut checked = line.starts_with("- [x] ");
        if checked || line.starts_with("- [ ] ") {
            if s.check(ui, &mut checked, &line[6..], true).changed() {
                *go = Some(Click::Toggle(i))
            }
            ui.add_space(8.);
            continue;
        }
        if links(line).next().is_some() {
            ui.horizontal_wrapped(|ui| {
                let mut rest = line;
                while let Some((before, next)) = rest.split_once("[[") {
                    let Some((name, after)) = next.split_once("]]") else {
                        break;
                    };
                    if !before.is_empty() {
                        ui.label(inline(before, s));
                    }
                    if ui.link(RichText::new(name).color(s.accent)).clicked() {
                        *go = Some(Click::Link(name.trim().to_owned()))
                    }
                    rest = after;
                }
                if !rest.is_empty() {
                    ui.label(inline(rest, s));
                }
            });
            continue;
        }
        let headings = line.chars().take_while(|c| *c == '#').count();
        let label = if (1..=3).contains(&headings) {
            ui.add_space(8.);
            Label::new(
                RichText::new(line[headings..].trim_start())
                    .font(bold(22. - headings as f32 * 2.))
                    .color(s.ink),
            )
        } else if let Some(t) = line.strip_prefix("- ") {
            Label::new(inline(&format!("•  {t}"), s))
        } else if let Some((num, t)) = line
            .split_once(". ")
            .filter(|(n, _)| n.parse::<u32>().is_ok())
        {
            Label::new(inline(&format!("{num}.  {t}"), s))
        } else {
            Label::new(inline(line, s))
        };
        if ui.add(label.wrap().sense(Sense::click())).clicked() {
            *edit = true;
            ui.memory_mut(|m| m.request_focus(Id::new(("body", id))))
        }
        ui.add_space(5.);
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn block_with_unicode() {
        let ctx = Context::default();
        let mut src = "Слово 🐳\n/за".to_string();
        let key = Id::new(2);
        insert(&ctx, key, &mut src, "- [ ] ", true);
        assert_eq!(src, "Слово 🐳\n- [ ] ");
    }
    #[test]
    fn links_and_styles() {
        assert_eq!(
            links("[[Идеи]] и [[План]]").collect::<Vec<_>>(),
            ["Идеи", "План"]
        );
        let job = inline("**Слово** и *текст*", Skin::new(false, 0));
        assert_eq!(job.text, "Слово и текст");
    }
}
