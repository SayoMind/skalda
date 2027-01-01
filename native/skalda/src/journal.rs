use crate::{model::Page, skin::*, tasks::Tracker};
use chrono::Local;
use eframe::egui::*;
use serde::{Deserialize, Serialize};

#[derive(Clone, Serialize, Deserialize)]
pub struct Revision {
    pub stamp: String,
    title: String,
    text: String,
    cover: usize,
    #[serde(default)]
    background: usize,
    #[serde(default)]
    emoji: Option<char>,
    #[serde(default)]
    assets: Vec<crate::media::Asset>,
    #[serde(default)]
    drawing: Option<crate::ink::Drawing>,
    #[serde(default)]
    photo: Option<usize>,
    tracker: Option<Tracker>,
}
impl Revision {
    pub fn from(p: &Page) -> Self {
        Self {
            stamp: now(),
            title: p.title.clone(),
            text: p.text.clone(),
            cover: p.cover,
            background: p.background,
            emoji: p.emoji,
            assets: p.assets.clone(),
            drawing: p.drawing.clone(),
            photo: p.photo,
            tracker: p.tracker.clone(),
        }
    }
    pub fn valid(&self) -> bool {
        self.background < 12 && self.cover <= 3 && self.tracker.as_ref().is_none_or(Tracker::valid)
    }
}
fn now() -> String {
    Local::now().format("%d.%m.%Y  ·  %H:%M:%S").to_string()
}
#[derive(Clone, Serialize, Deserialize)]
pub struct Message {
    pub author: String,
    pub stamp: String,
    pub body: String,
}
#[derive(Clone, Default, Serialize, Deserialize)]
pub struct Thread {
    pub messages: Vec<Message>,
    pub resolved: bool,
    pub quote: String,
}
impl Thread {
    pub fn reply(&mut self, body: &str) {
        self.messages.push(Message {
            author: std::env::var("USERNAME").unwrap_or("Я".into()),
            stamp: now(),
            body: body.trim().into(),
        })
    }
}
#[derive(Default)]
pub struct Draft {
    pub text: String,
    pub reply: Option<usize>,
    pub resolved: bool,
    pub quote: String,
}
impl Page {
    pub fn checkpoint(&mut self, revision: Revision) {
        self.history.insert(0, revision);
        self.history.truncate(30);
    }
    pub fn restore(&mut self, i: usize) {
        let old = self.history[i].clone();
        self.checkpoint(Revision::from(self));
        self.title = old.title;
        self.text = old.text;
        self.cover = old.cover;
        self.background = old.background;
        self.emoji = old.emoji;
        self.assets = old.assets;
        self.drawing = old.drawing;
        self.photo = old.photo;
        self.tracker = old.tracker;
    }
    pub fn history_panel(&mut self, ui: &mut Ui, s: Skin) -> bool {
        let mut changed = false;
        if action(ui, s, "Сохранить версию", true) {
            self.checkpoint(Revision::from(self));
            changed = true
        }
        ui.add_space(10.);
        let mut restore = None;
        if self.history.is_empty() {
            ui.label(crate::locale::tr(
                "Изменения страницы будут появляться здесь.",
            ));
        }
        for (i, snap) in self.history.iter().enumerate() {
            ui.push_id(i, |ui| {
                card(ui, s, |ui| {
                    ui.label(RichText::new(&snap.stamp).size(12.).color(s.muted));
                    ui.label(RichText::new(&snap.title).font(bold(15.)));
                    let body = snap.tracker.as_ref().map(Tracker::markdown);
                    ui.add(
                        Label::new(
                            body.as_deref()
                                .unwrap_or(&snap.text)
                                .chars()
                                .take(185)
                                .collect::<String>(),
                        )
                        .wrap(),
                    );
                    if action(ui, s, "Восстановить", false) {
                        restore = Some(i)
                    }
                });
            });
            ui.add_space(6.);
        }
        if let Some(i) = restore {
            self.restore(i);
            changed = true
        }
        changed
    }
    pub fn comments_panel(&mut self, ui: &mut Ui, s: Skin, draft: &mut Draft) -> bool {
        let mut changed = false;
        let mut focus_reply = false;
        if draft.resolved || self.threads.iter().any(|t| t.resolved) {
            let mut filters = draft.resolved as usize;
            segments(ui, s, &["Открытые", "Завершённые"], &mut filters);
            draft.resolved = filters != 0;
            ui.add_space(8.);
        }
        for (i, t) in self.threads.iter_mut().enumerate() {
            if t.resolved != draft.resolved {
                continue;
            }
            ui.push_id(i, |ui| {
                for (j, msg) in t.messages.iter().enumerate() {
                    Frame::NONE
                        .fill(s.plate)
                        .corner_radius(R_CONTROL)
                        .inner_margin(10)
                        .show(ui, |ui| {
                            ui.set_min_width(ui.available_width());
                            if j == 0 && !t.quote.is_empty() {
                                ui.add(
                                    Label::new(RichText::new(&t.quote).italics().color(s.muted))
                                        .wrap(),
                                );
                            }
                            let b = ui.allocate_space(vec2(ui.available_width(), 21.)).1;
                            let stamp = ui.painter().layout_no_wrap(
                                msg.stamp.clone(),
                                FontId::proportional(11.),
                                s.muted,
                            );
                            let w = (b.width() - stamp.size().x - 42.).max(60.).min(
                                ui.painter()
                                    .layout_no_wrap(msg.author.clone(), medium(13.), s.ink)
                                    .size()
                                    .x
                                    + 2.,
                            );
                            s.text(
                                ui.painter(),
                                r(b.left(), b.top(), w, 21.),
                                &msg.author,
                                medium(13.),
                                s.ink,
                            );
                            s.text(
                                ui.painter(),
                                r(b.left() + w + 6., b.top(), b.width() - w - 36., 21.),
                                &msg.stamp,
                                FontId::proportional(11.),
                                s.muted,
                            );
                            let menu = s.glyph(
                                ui,
                                r(b.right() - 26., b.top() - 3., 26., 26.),
                                crate::Icon::More,
                                "Действия обсуждения",
                                false,
                            );
                            Popup::menu(&menu).show(|ui| {
                                ui.set_width(195.);
                                if !t.resolved && action(ui, s, "Ответить", false) {
                                    draft.reply = Some(i);
                                    focus_reply = true;
                                    draft.quote.clear();
                                    ui.close();
                                }
                                if action(
                                    ui,
                                    s,
                                    if t.resolved {
                                        "Открыть снова"
                                    } else {
                                        "Завершить обсуждение"
                                    },
                                    false,
                                ) {
                                    t.resolved ^= true;
                                    if draft.reply == Some(i) {
                                        draft.reply = None;
                                    }
                                    changed = true;
                                    ui.close();
                                }
                            });
                            ui.add(
                                Label::new(RichText::new(&msg.body).size(12.).color(s.muted))
                                    .wrap(),
                            );
                        });
                    ui.add_space(6.);
                }
            });
        }
        if !draft.resolved {
            if draft.reply.is_some() || !draft.quote.is_empty() {
                ui.horizontal(|ui| {
                    ui.label(if draft.reply.is_some() {
                        "Ответ в обсуждении"
                    } else {
                        "К выделенному тексту"
                    });
                    if ui.small_button(crate::locale::tr("Отмена")).clicked() {
                        *draft = Default::default()
                    }
                });
            }
            let input = Frame::NONE
                .fill(s.well)
                .corner_radius(crate::skin::R_CONTROL)
                .inner_margin(8)
                .show(ui, |ui| {
                    let editor = ui.add(
                        TextEdit::multiline(&mut draft.text)
                            .frame(false)
                            .desired_width(f32::INFINITY)
                            .desired_rows(1)
                            .hint_text(crate::locale::tr("Напишите комментарий…"))
                            .font(FontId::proportional(13.)),
                    );
                    if focus_reply {
                        editor.request_focus();
                        editor.scroll_to_me(Some(Align::Center));
                    }
                });
            s.inner_light(ui.painter(), input.response.rect);
            if !draft.text.trim().is_empty() {
                let send =
                    Rect::from_min_size(ui.next_widget_position(), vec2(ui.available_width(), 34.));
                if crate::panels::primary(ui, s, send, "Отправить") {
                    if let Some(t) = draft.reply.and_then(|i| self.threads.get_mut(i)) {
                        t.reply(&draft.text)
                    } else {
                        let mut t = Thread {
                            quote: draft.quote.clone(),
                            ..Default::default()
                        };
                        t.reply(&draft.text);
                        self.threads.insert(0, t);
                    }
                    *draft = Default::default();
                    changed = true
                }
            }
        }
        changed
    }
}
pub fn card(ui: &mut Ui, s: Skin, content: impl FnOnce(&mut Ui)) {
    Frame::NONE
        .fill(s.plate)
        .corner_radius(10)
        .inner_margin(12)
        .show(ui, |ui| {
            ui.set_min_width(ui.available_width());
            content(ui);
        });
}
pub fn action(ui: &mut Ui, s: Skin, name: &str, active: bool) -> bool {
    let b = r(
        ui.next_widget_position().x,
        ui.next_widget_position().y,
        ui.available_width(),
        34.,
    );
    if !active {
        s.raised(ui.painter(), b, s.plate)
    }
    s.button(ui, b, name, name, active)
}
pub fn segments(ui: &mut Ui, s: Skin, names: &[&str], selected: &mut usize) {
    let pos = ui.next_widget_position();
    let w = ui.available_width();
    s.picker_strip(ui, r(pos.x, pos.y, w, 36.), names, selected);
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn restoration_is_reversible_and_keeps_threads() {
        let mut p = Page {
            title: "До".into(),
            ..Default::default()
        };
        p.checkpoint(Revision::from(&p));
        p.title = "После".into();
        p.threads.push(Thread::default());
        p.restore(0);
        assert_eq!(p.title, "До");
        p.restore(0);
        assert_eq!(p.title, "После");
        assert_eq!(p.threads.len(), 1)
    }
}
