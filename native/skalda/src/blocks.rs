use crate::{
    editor::{self, Click},
    journal::action,
    skin::*,
};
use eframe::egui::*;
use std::collections::HashMap;

fn split(text: &str) -> Vec<&str> {
    let mut out = vec![];
    let mut lines = text.split_inclusive('\n').peekable();
    let mut offset = 0;
    while let Some(line) = lines.next() {
        let start = offset;
        offset += line.len();
        if line.starts_with("\x60\x60\x60") {
            for rest in lines.by_ref() {
                offset += rest.len();
                if rest.starts_with("\x60\x60\x60") {
                    break;
                }
            }
        } else if line.starts_with('|') && line.trim_end().ends_with('|') {
            while let Some(rest) =
                lines.next_if(|s| s.starts_with('|') && s.trim_end().ends_with('|'))
            {
                offset += rest.len()
            }
        } else if line.starts_with(">> ") {
            while let Some(rest) = lines.next_if(|s| s.starts_with("  ")) {
                offset += rest.len()
            }
        }
        out.push(
            text[start..offset]
                .strip_suffix('\n')
                .unwrap_or(&text[start..offset]),
        );
    }
    if text.ends_with('\n') {
        out.push("")
    }
    out
}
#[derive(Default)]
pub struct Blocks {
    pub selected: Option<(usize, usize)>,
    pub editing: Option<(usize, usize)>,
    focus: bool,
    layout: Option<(usize, u32, u32, u64)>,
    heights: Vec<f32>,
    scroll: Option<(usize, usize)>,
    undo: HashMap<usize, History>,
    drag: Option<(usize, usize)>,
}
#[derive(Default)]
struct History {
    past: Vec<String>,
    future: Vec<String>,
    after: String,
}
enum Op {
    Remove,
    Duplicate,
    Move(usize),
    Replace(String),
    New,
    Link,
}
impl Blocks {
    pub fn reset(&mut self) {
        self.selected = None;
        self.editing = None;
        self.drag = None;
        self.focus = false
    }
    pub fn history(&mut self, id: usize, body: &mut String, redo: bool) -> bool {
        let Some(h) = self.undo.get_mut(&id) else {
            return false;
        };
        if h.after != *body {
            return false;
        }
        let (from, to) = if redo {
            (&mut h.future, &mut h.past)
        } else {
            (&mut h.past, &mut h.future)
        };
        let Some(next) = from.pop() else { return false };
        to.push(std::mem::replace(body, next));
        h.after = body.clone();
        self.reset();
        true
    }
    fn apply(&mut self, id: usize, body: &mut String, i: usize, op: Op) {
        let mut pieces = split(body);
        if i >= pieces.len() {
            return;
        }
        let replacement;
        self.reset();
        match op {
            Op::Remove => {
                pieces.remove(i);
            }
            Op::Duplicate => pieces.insert(i + 1, pieces[i]),
            Op::New => {
                pieces.insert(i + 1, "");
                self.editing = Some((id, i + 1));
                self.focus = true;
            }
            Op::Replace(text) => {
                replacement = text;
                pieces[i] = &replacement;
            }
            Op::Move(target) => {
                let item = pieces.remove(i);
                pieces.insert(target.min(pieces.len()), item);
            }
            Op::Link => {
                replacement = format!("<!--sync:{}--> {}", crate::relations::uid(), pieces[i]);
                pieces[i] = &replacement;
            }
        }
        let next = pieces.join("\n");
        if next != *body {
            let h = self.undo.entry(id).or_default();
            if h.after != *body {
                h.past.clear()
            }
            h.future.clear();
            h.past.push(std::mem::replace(body, next));
            h.after = body.clone();
            while h.past.len() > 64
                || h.past.iter().map(String::len).sum::<usize>() > 8 * 1024 * 1024
            {
                h.past.remove(0);
            }
        }
    }
    pub fn render(
        &mut self,
        ui: &mut Ui,
        s: Skin,
        id: usize,
        body: &mut String,
        go: &mut Option<Click>,
    ) -> bool {
        let parts = split(body);
        let long = parts.len() > 128;
        if long {
            use std::hash::{Hash, Hasher};
            let mut h = std::hash::DefaultHasher::new();
            body.hash(&mut h);
            let key = (
                id,
                ui.available_width().to_bits(),
                ui.ctx().pixels_per_point().to_bits(),
                h.finish(),
            );
            if self.layout != Some(key) {
                self.layout = Some(key);
                self.heights = vec![0.; parts.len()];
            }
        }
        let mut op = None;
        let mut line = 0;
        let mut replacement = None;
        let pointer = ui.input(|i| i.pointer.hover_pos());
        let mut follow = self.scroll.take();
        for (i, block) in parts.iter().enumerate() {
            let key = (id, i);
            let start = ui.next_widget_position();
            if follow == Some(key) {
                ui.scroll_to_rect(Rect::from_min_size(start, vec2(1., 24.)), Some(Align::TOP));
                follow = None;
            }
            if long
                && self.editing != Some(key)
                && self.selected != Some(key)
                && self.drag != Some(key)
            {
                let height = self.heights[i];
                if height > 0.
                    && (start.y + height < ui.clip_rect().top() - 48.
                        || start.y > ui.clip_rect().bottom() + 48.)
                {
                    ui.add_space(height);
                    ui.skip_ahead_auto_ids(1);
                    line += block.bytes().filter(|v| *v == 10).count() + 1;
                    continue;
                }
            }
            let mut clicked = false;
            let mut event = None;
            ui.push_id(key, |ui| {
                ui.set_min_width(ui.available_width());
                if self.editing == Some(key) {
                    let prefix = sync(block);
                    let mut value = prefix.map_or(*block, |(_, v)| v).to_string();
                    let field = if prefix.is_some() {
                        TextEdit::singleline(&mut value)
                    } else {
                        TextEdit::multiline(&mut value)
                    }
                    .id_salt("block")
                    .frame(false)
                    .desired_rows(1)
                    .desired_width(f32::INFINITY)
                    .font(FontId::proportional(15.))
                    .hint_text(crate::locale::tr("Введите текст"))
                    .show(ui);
                    if self.focus {
                        field.response.request_focus();
                        self.focus = false
                    }
                    if field.response.changed() {
                        replacement = Some((
                            i,
                            if let Some((k, _)) = prefix {
                                format!("<!--sync:{k}--> {value}")
                            } else {
                                value
                            },
                        ))
                    }
                    if field.response.lost_focus() || ui.input(|inp| inp.key_pressed(Key::Escape)) {
                        self.editing = None
                    }
                    ui.add_space(5.);
                } else if *block == "[toc]" {
                    crate::journal::card(ui, s, |ui| {
                        ui.label(RichText::new(crate::locale::tr("Содержание")).font(bold(14.)));
                        for (j, p) in parts.iter().enumerate() {
                            if p.starts_with('#')
                                && ui
                                    .link(
                                        RichText::new(p.trim_start_matches('#').trim())
                                            .color(s.accent),
                                    )
                                    .clicked()
                            {
                                self.scroll = Some((id, j));
                                ui.ctx().request_repaint()
                            }
                        }
                    });
                } else if let Some(cols) = block.strip_prefix("::: ").filter(|v| v.contains(" || "))
                {
                    let values: Vec<_> = cols.splitn(4, " || ").collect();
                    ui.columns(values.len(), |list| {
                        for (col, value) in list.iter_mut().zip(values) {
                            crate::journal::card(col, s, |ui| {
                                ui.label(editor::inline(value, s));
                            });
                        }
                    });
                } else if let Some(eq) = block.strip_prefix("$$").and_then(|v| v.strip_suffix("$$"))
                {
                    ui.vertical_centered(|ui| {
                        ui.label(RichText::new(typeset(eq.trim())).size(23.).color(s.ink));
                    });
                    ui.add_space(8.);
                } else if let Some((_, value)) = sync(block) {
                    crate::journal::card(ui, s, |ui| {
                        ui.label(
                            RichText::new(crate::locale::tr("Синхронизированный блок"))
                                .size(12.)
                                .color(s.accent),
                        );
                        clicked = ui
                            .add(Label::new(editor::inline(value, s)).sense(Sense::click()))
                            .clicked();
                    });
                } else if block.is_empty() {
                    ui.add_space(9.)
                } else {
                    editor::preview(ui, s, block, id, &mut clicked, &mut event);
                }
            });
            if long {
                self.heights[i] = ui.next_widget_position().y - start.y;
            }
            if let Some(ev) = event {
                *go = Some(match ev {
                    Click::Toggle(local) => Click::Toggle(line + local),
                    other => other,
                })
            }
            line += block.bytes().filter(|v| *v == 10).count() + 1;
            if clicked {
                self.editing = Some(key);
                self.focus = true;
                self.selected = None;
                ui.ctx().request_repaint()
            }
            let rect = Rect::from_min_max(
                pos2(start.x - 30., start.y),
                pos2(ui.max_rect().right(), ui.cursor().min.y),
            );
            if !ui.clip_rect().intersects(rect) {
                continue;
            }
            let over = pointer.is_some_and(|p| {
                rect.contains(p) && ui.clip_rect().expand2(vec2(31., 0.)).contains(p)
            });
            if (over
                || self.selected == Some(key)
                || self.drag == Some(key)
                || ui
                    .input(|v| v.pointer.press_origin())
                    .is_some_and(|p| rect.contains(p)))
                && !block.is_empty()
            {
                let handle = r(start.x - 29., start.y, 26., 26.);
                let mut gutter = ui.new_child(UiBuilder::new().max_rect(handle));
                gutter.set_clip_rect(ui.clip_rect().expand2(vec2(31., 0.)));
                let resp = gutter
                    .interact(handle, Id::new(("grip", id, i)), Sense::click_and_drag())
                    .on_hover_cursor(CursorIcon::Grab)
                    .on_hover_text("Действия с блоком · перетащите для перемещения");
                if resp.hovered() || self.selected == Some(key) {
                    s.raised(gutter.painter(), handle, s.plate)
                }
                crate::draw_icon(
                    gutter.painter(),
                    handle.center(),
                    crate::Icon::Grip,
                    s.icon,
                    false,
                );
                if resp.clicked() {
                    self.selected = Some(key)
                }
                if resp.drag_started() {
                    self.drag = Some(key)
                }
            }
            if let Some((page, source)) = self.drag
                && page == id
                && over
                && i != source
            {
                let below = pointer.unwrap().y > rect.center().y;
                ui.painter().hline(
                    start.x..=rect.right(),
                    if below { rect.bottom() } else { rect.top() },
                    (2., s.accent),
                );
                if ui.input(|inp| inp.pointer.any_released()) {
                    op = Some((
                        source,
                        Op::Move(i + usize::from(below) - usize::from(source < i)),
                    ))
                }
            }
        }
        if ui.input(|v| !v.pointer.primary_down()) {
            self.drag = None
        }
        if let Some((page, i)) = self.selected
            && page == id
            && let Some(block) = parts.get(i)
        {
            let mut open = true;
            Window::new(crate::locale::tr("Блок"))
                .id(Id::new("block-tools"))
                .anchor(Align2::RIGHT_TOP, [-20., 122.])
                .resizable(false)
                .collapsible(false)
                .fade_in(crate::skin::duration(0.18) > 0.)
                .open(&mut open)
                .frame(
                    Frame::window(ui.style())
                        .fill(s.overlay())
                        .inner_margin(16)
                        .corner_radius(12)
                        .stroke(Stroke::NONE),
                )
                .show(ui.ctx(), |ui| {
                    ui.set_width(245.);
                    if action(ui, s, "Изменить", true) {
                        self.editing = Some((id, i));
                        self.focus = true;
                        self.selected = None
                    }
                    for (name, cmd) in [
                        ("Добавить ниже", Op::New),
                        ("Дублировать", Op::Duplicate),
                        ("Выше", Op::Move(i.saturating_sub(1))),
                        ("Ниже", Op::Move(i + 1)),
                    ] {
                        if action(ui, s, name, false) {
                            op = Some((i, cmd))
                        }
                    }
                    if !block.contains('\n') {
                        if let Some((_, value)) = sync(block) {
                            if action(ui, s, "Отвязать", false) {
                                op = Some((i, Op::Replace(value.into())))
                            }
                        } else if action(ui, s, "Создать и скопировать связь", false)
                        {
                            op = Some((i, Op::Link))
                        }
                    }
                    if action(ui, s, "Копировать", false) {
                        ui.ctx().copy_text(block.to_string());
                        self.selected = None
                    }
                    if action(ui, s, "Удалить", false) {
                        op = Some((i, Op::Remove))
                    }
                });
            if !open {
                self.selected = None
            }
        }
        if let Some((i, action)) = op {
            let copy = matches!(action, Op::Link);
            self.apply(id, body, i, action);
            if copy && let Some(item) = split(body).get(i) {
                ui.ctx().copy_text(item.to_string());
            }
            ui.ctx().request_repaint();
            return true;
        }
        if let Some((i, text)) = replacement {
            let mut p = parts;
            if text.lines().count() > 1 || text.ends_with('\n') {
                let parts = split(&text);
                if parts.len() > 1 {
                    self.editing = Some((id, i + parts.len() - 1));
                    self.focus = true;
                }
            }
            if let Some((key, _)) = sync(&text) {
                for entry in &mut p {
                    if sync(entry).is_some_and(|(k, _)| k == key) {
                        *entry = &text;
                    }
                }
            }
            p[i] = &text;
            *body = p.join("\n");
            return true;
        }
        false
    }
}
pub fn sync(line: &str) -> Option<(&str, &str)> {
    line.strip_prefix("<!--sync:")?.split_once("--> ")
}
pub fn propagate(pages: &mut [crate::model::Page], source: usize) {
    let values: HashMap<_, _> = pages[source]
        .text
        .lines()
        .filter_map(sync)
        .map(|(k, v)| (k.to_owned(), v.to_owned()))
        .collect();
    if values.is_empty() {
        return;
    }
    for (id, page) in pages.iter_mut().enumerate() {
        if id == source || page.deleted || !page.text.contains("<!--sync:") {
            continue;
        }
        let next = page
            .text
            .split('\n')
            .map(|line| {
                if let Some((key, _)) = sync(line)
                    && let Some(v) = values.get(key)
                {
                    format!("<!--sync:{key}--> {v}")
                } else {
                    line.into()
                }
            })
            .collect::<Vec<_>>()
            .join("\n");
        if next != page.text {
            page.text = next
        }
    }
}
fn typeset(s: &str) -> String {
    let mut value = s.to_owned();
    for (source, to) in [
        (r"\alpha", "α"),
        (r"\beta", "β"),
        (r"\pi", "π"),
        (r"\sum", "∑"),
        (r"\sqrt", "√"),
        (r"\times", "×"),
        (r"\cdot", "·"),
        (r"\infty", "∞"),
        (r"\le", "≤"),
        (r"\ge", "≥"),
        ("^2", "²"),
        ("^3", "³"),
        ("_1", "₁"),
        ("_2", "₂"),
    ] {
        value = value.replace(source, to)
    }
    value
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn structure() {
        let mut b = Blocks::default();
        let mut text =
            "Ввод\n\x60\x60\x60js\n42\n\x60\x60\x60\n| A |\n| B |\n>> Пример\n  ответ".to_string();
        let old = text.clone();
        assert_eq!(split(&text).len(), 4);
        b.apply(1, &mut text, 1, Op::Move(3));
        assert!(text.ends_with("\x60\x60\x60"));
        assert!(b.history(1, &mut text, false));
        assert_eq!(text, old);
        assert!(b.history(1, &mut text, true));
        assert!(text.ends_with("\x60\x60\x60"));
    }
}
