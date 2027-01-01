#![windows_subsystem = "windows"]
mod backup;
mod blocks;
mod editor;
mod emoji;
mod formula;
mod import;
mod ink;
mod journal;
mod lan;
mod locale;
mod panels;
use locale::tr;
mod cascade;
mod icons;
mod landscape;
mod material;
mod media;
mod model;
mod relations;
mod runner;
mod search;
mod setup;
mod sharing;
mod sidebar;
mod skin;
use icons::{Icon, draw_icon};
mod tasks;
mod transfer;
use eframe::egui::*;
use model::Book;
use skin::*;
use std::{
    path::PathBuf,
    time::{Duration, Instant},
};

#[derive(PartialEq, Clone, Copy)]
enum Panel {
    None,
    Settings,
    Actions,
    Templates,
    Appearance,
    History,
    Export,
    Comments,
    Links,
}
struct Tree {
    snippets: std::collections::HashMap<usize, String>,
    query: String,
    mode: usize,
    rows: Vec<(usize, usize, bool)>,
}
impl Tree {
    fn build(
        book: &Book,
        index: &mut Option<search::Index>,
        query: &str,
        mode: usize,
        folded: &std::collections::HashSet<usize>,
    ) -> Self {
        if !query.trim().is_empty() {
            if index.is_none() {
                *index = search::Index::build(book)
            }
            if let Some(hits) = index.as_ref().and_then(|db| db.find(query, book, mode))
                && !hits.is_empty()
            {
                let rows = hits.iter().map(|(i, _)| (*i, 0, false)).collect();
                return Self {
                    query: query.into(),
                    mode,
                    rows,
                    snippets: hits.into_iter().collect(),
                };
            }
        }
        let list = book.listing(mode, query);
        let mut rows = Vec::with_capacity(list.len());
        let mut skip = None;
        for (j, &(id, depth)) in list.iter().enumerate() {
            if skip.is_some_and(|parent| depth > parent) {
                continue;
            }
            let branch = list.get(j + 1).is_some_and(|&(_, d)| d > depth);
            skip = if branch && folded.contains(&id) {
                Some(depth)
            } else {
                None
            };
            rows.push((id, depth, branch));
        }
        Self {
            snippets: Default::default(),
            query: query.to_string(),
            mode,
            rows,
        }
    }
}
fn egui_scroll(ui: &Ui, salt: impl std::hash::Hash) -> f32 {
    eframe::egui::scroll_area::State::load(ui.ctx(), ui.make_persistent_id(salt))
        .map_or(0., |s| s.offset.y)
}
struct Client {
    book: Book,
    path: PathBuf,
    _lock: std::fs::File,
    dirty: Option<Instant>,
    status: String,
    mode: usize,
    query: String,
    find: bool,
    focus_title: bool,
    compact: bool,
    edit: bool,
    panel: Panel,
    first: usize,
    reveal: bool,
    index: Option<search::Index>,
    tree: Option<Tree>,
    folded: std::collections::HashSet<usize>,
    media: media::Cache,
    materials: material::Materials,
    motion: bool,
    blocks: blocks::Blocks,
    sharing: sharing::Sharing,
    installer: Option<setup::Setup>,
    runner: runner::Runner,
    shots: Option<PathBuf>,
    live_scene: Option<String>,
    force_bar: bool,
    appearance_section: usize,
    word_count: Option<(usize, usize)>,
    frame: usize,
    insert_menu: bool,
    drafts: std::collections::HashMap<usize, journal::Draft>,
    baseline: Option<(usize, journal::Revision)>,
    last_checkpoint: Option<(usize, Instant)>,
}
impl Client {
    fn new(book: Book, path: PathBuf, lock: std::fs::File) -> Self {
        Self {
            book,
            path,
            _lock: lock,
            dirty: None,
            status: String::new(),
            mode: 0,
            query: String::new(),
            find: false,
            focus_title: false,
            compact: false,
            edit: false,
            panel: Panel::None,
            first: 0,
            reveal: true,
            index: None,
            tree: None,
            folded: Default::default(),
            media: Default::default(),
            materials: Default::default(),
            motion: material::motion_allowed() && std::env::var_os("SKALDA_RUST_SHOTS").is_none(),
            blocks: Default::default(),
            sharing: Default::default(),
            installer: None,
            runner: Default::default(),
            force_bar: false,
            appearance_section: 0,
            word_count: None,
            live_scene: std::env::var("SKALDA_RUST_SCENE").ok(),
            shots: std::env::var_os("SKALDA_RUST_SHOTS").map(PathBuf::from),
            frame: 0,
            insert_menu: false,
            drafts: Default::default(),
            baseline: None,
            last_checkpoint: None,
        }
    }
    fn change(&mut self) {
        self.word_count = None;
        self.index = None;
        self.baseline = None;
        self.tree = None;
        self.dirty = Some(Instant::now())
    }
    fn save(&mut self) {
        if self.dirty.is_none() || self.shots.is_some() {
            return;
        }
        match self.book.save(&self.path) {
            Ok(()) => {
                self.dirty = None;
                if self.status.starts_with("Ошибка сохранения") {
                    self.status.clear()
                }
            }
            Err(e) => {
                self.status = format!("Ошибка сохранения: {e}");
                self.change()
            }
        }
    }
    fn open(&mut self, i: usize) {
        self.blocks.reset();
        self.insert_menu = false;
        self.book.open(i);
        self.word_count = None;
        self.reveal = true;
        let mut parent = self.book.pages[i].parent;
        while let Some(p) = parent {
            self.folded.remove(&p);
            parent = self.book.pages[p].parent;
        }
        self.focus_title = false;
        self.panel = Panel::None;
        self.edit = false;
        self.change()
    }
    fn create(&mut self, child: bool) {
        if child {
            self.folded.remove(&self.book.active);
        }
        self.insert_menu = false;
        self.book.create(child.then_some(self.book.active));
        self.reveal = true;
        self.edit = true;
        self.focus_title = true;
        self.mode = 0;
        self.query.clear();
        self.panel = Panel::None;
        self.change()
    }
    fn close(&mut self, i: usize, trash: bool) {
        self.book.close(i, trash);
        if trash {
            relations::refresh(&mut self.book.pages)
        }
        self.reveal = true;
        self.edit = false;
        self.change()
    }
    fn shortcuts(&mut self, ctx: &Context) {
        let ctrl = |k| ctx.input_mut(|i| i.consume_key(Modifiers::CTRL, k));
        if !ctx.wants_keyboard_input() && !self.edit {
            let redo = ctrl(Key::Y);
            let id = self.book.active;
            if (redo || ctrl(Key::Z))
                && self.blocks.history(id, &mut self.book.pages[id].text, redo)
            {
                blocks::propagate(&mut self.book.pages, id);
                self.change()
            }
        }
        if ctrl(Key::Backslash) {
            self.compact ^= true
        }
        let previous =
            ctx.input_mut(|i| i.consume_key(Modifiers::CTRL | Modifiers::SHIFT, Key::Tab));
        if previous || ctrl(Key::Tab) {
            let n = self.book.tabs.len();
            let current = self
                .book
                .tabs
                .iter()
                .position(|&i| i == self.book.active)
                .unwrap_or_default();
            let next = (current + if previous { n - 1 } else { 1 }) % n;
            self.open(self.book.tabs[next]);
        }
        if ctrl(Key::N) {
            self.create(false)
        }
        if ctrl(Key::P) || ctrl(Key::F) || ctrl(Key::K) {
            self.compact = false;
            self.find = true;
            self.mode = 0;
        }
        if ctrl(Key::S) {
            self.save()
        }
        if ctrl(Key::W) {
            self.close(self.book.active, false)
        }
        if ctrl(Key::E) {
            self.edit = !self.edit
        }
        if ctx.input(|i| i.key_pressed(Key::Escape)) {
            if self.sharing.dismiss() {
                return;
            }
            if !self.query.is_empty() {
                self.query.clear();
                return;
            }
            self.blocks.reset();
            if self.insert_menu {
                self.insert_menu = false;
                return;
            }
            if self.panel != Panel::None {
                self.panel = Panel::None;
                return;
            }
            self.panel = Panel::None;
            self.insert_menu = false;
            self.query.clear();
            self.edit = false;
        }
        let files = ctx.input(|i| i.raw.dropped_files.clone());
        for file in files {
            if let Some(path) = file.path {
                let ext = path
                    .extension()
                    .unwrap_or_default()
                    .to_string_lossy()
                    .to_ascii_lowercase();
                if media::supported(&ext) {
                    match media::Asset::store(&path, &self.path) {
                        Ok(file) => {
                            let p = &mut self.book.pages[self.book.active];
                            p.checkpoint(journal::Revision::from(p));
                            if file.image() && self.panel == Panel::Appearance {
                                p.photo = Some(p.assets.len());
                                self.panel = Panel::None;
                            }
                            p.assets.push(file);
                            self.change()
                        }
                        Err(e) => self.status = e.to_string(),
                    }
                    continue;
                }
                if path.is_dir() && path.join("workspace.json").is_file() {
                    if let Err(e) = std::env::current_exe().and_then(|exe| {
                        std::process::Command::new(exe)
                            .env("SKALDA_RUST_HOME", path)
                            .spawn()
                    }) {
                        self.status = e.to_string()
                    }
                    continue;
                }
                if ext == "zip" {
                    match backup::read(&path, &self.path) {
                        Ok(Some(dir)) => {
                            self.status = match std::env::current_exe().and_then(|exe| {
                                std::process::Command::new(exe)
                                    .env("SKALDA_RUST_HOME", &dir)
                                    .spawn()
                            }) {
                                Ok(_) => format!("Копия открыта отдельно в {}", dir.display()),
                                Err(e) => e.to_string(),
                            };
                            continue;
                        }
                        Err(e) => {
                            self.status = e.to_string();
                            continue;
                        }
                        _ => {}
                    }
                }
                let result = match Some(ext.as_str()) {
                    Some("db") => import::read_into(&path, Some(&self.path)),
                    Some("zip") => import::archive::read(&path, &self.path),
                    Some("xlsx" | "csv" | "json") => {
                        transfer::import(&path).map_err(|e| e.to_string())
                    }
                    Some("md" | "txt") => std::fs::read_to_string(&path)
                        .map(|text| {
                            vec![model::Page {
                                title: path
                                    .file_stem()
                                    .unwrap_or_default()
                                    .to_string_lossy()
                                    .into(),
                                text,
                                ..Default::default()
                            }]
                        })
                        .map_err(|e| e.to_string()),
                    _ => Err(
                        "Поддерживаются текст, базы Skalda, таблицы, изображения, PDF и медиафайлы"
                            .into(),
                    ),
                };
                match result {
                    Ok(mut pages) => {
                        let id = self.book.pages.len();
                        for page in &mut pages {
                            if let Some(index) = &mut page.parent {
                                *index += id;
                            }
                        }
                        self.book.pages.extend(pages);
                        self.open(id);
                        self.mode = 0;
                        self.query.clear()
                    }
                    Err(e) => self.status = e,
                }
            }
        }
    }
    fn document(&mut self, ui: &mut Ui, s: Skin, b: Rect) {
        let id = self.book.active;
        let p = ui.painter().clone();
        let (s, head, covered) = self.cascade(ui, s, b);
        if id != self.book.active {
            return;
        }
        let sheet = Rect::from_min_max(pos2(b.left(), head.bottom() - 16.), b.max);
        s.shade(&p, sheet, R_SHEET, 16);
        {
            let h = if !covered {
                20.
            } else if s.dark {
                32.
            } else {
                28.
            };
            gradient(
                &p,
                r(head.left(), sheet.top() - h, head.width(), h),
                0,
                Color32::TRANSPARENT,
                if !covered {
                    alpha(0x100c0b, if s.dark { 0.32 } else { 0.09 })
                } else if s.dark {
                    alpha(0, 0.56)
                } else {
                    alpha(0x0c121a, 0.26)
                },
            );
        }
        self.materials.paper(&p, sheet, s, !self.book.smooth_paper);
        rim(
            &p,
            sheet,
            R_SHEET,
            if s.dark {
                alpha(0xfffaf4, 0.12)
            } else {
                alpha(0xffffff, 0.94)
            },
        );
        if self.panel == Panel::Settings {
            self.preferences(ui, s, sheet);
            return;
        }
        let tracker = self.book.pages[id].tracker.is_some();
        let narrow = ui.ctx().content_rect().width() <= 960.;
        let (limit, left, right) = if tracker || self.book.wide {
            (1500., 26., 26.)
        } else if narrow {
            (750., 36., 26.)
        } else {
            (750., 66., 44.)
        };
        let width = sheet.width().min(limit) - left - right;
        let key = Id::new("sheet-entry");
        let now = ui.input(|i| i.time);
        let start = ui.ctx().data_mut(|d| {
            let v = d.get_temp_mut_or_insert_with(key, || (id, now - 1.));
            if v.0 != id {
                *v = (id, now)
            }
            v.1
        });
        let enter = if self.motion && self.shots.is_none() {
            ease((now - start) as f32 / 0.21)
        } else {
            1.
        };
        if enter < 1. {
            ui.ctx().request_repaint();
        }
        let top = if tracker {
            18.
        } else if narrow {
            20.
        } else {
            26.
        };
        let area = r(
            sheet.center().x - (width + right - left) / 2.,
            sheet.top() + top + (1. - enter) * 7.,
            width + 10.,
            sheet.height() - top - 16.,
        );
        let mut updated = false;
        let mut click = None;
        if self.baseline.as_ref().is_none_or(|(i, _)| *i != id)
            && self
                .last_checkpoint
                .is_none_or(|(prev, start)| prev != id || start.elapsed() > Duration::from_secs(60))
        {
            self.baseline = Some((id, journal::Revision::from(&self.book.pages[id])));
        }
        ui.scope_builder(UiBuilder::new().max_rect(area), |ui| {
            ui.set_opacity(enter);
            let view = self.book.pages[id].tracker.as_ref().map(|t| t.view);
            let scene = self.shots.as_ref().map(|_| self.frame / 12);
            let mut document = ScrollArea::vertical()
                .auto_shrink(false)
                .id_salt(("document", id, self.edit, view, scene));
            if self.shots.is_some()
                && area.height() < 540.
                && self.book.pages[id]
                    .tracker
                    .as_ref()
                    .is_some_and(|t| t.relation_draft.expanded)
            {
                document = document.vertical_scroll_offset(315.);
            }
            document.show(ui, |ui| {
                ui.set_width(width);
                if self.sharing.banner(ui, s, id) {
                    let page = &self.book.pages[id];
                    let copy = model::Page {
                        title: format!("{} · копия", page.name()),
                        text: page.text.clone(),
                        emoji: page.emoji,
                        background: page.background,
                        cover: page.cover,
                        ..Default::default()
                    };
                    self.book.pages.push(copy);
                    self.open(self.book.pages.len() - 1);
                    ui.ctx().request_discard("copy shared document");
                    return;
                }
                if let Some(c) = self.book.pages[id].emoji.filter(|_| !tracker) {
                    let (b, hit) = ui.allocate_exact_size(Vec2::splat(38.), Sense::click());
                    emoji::paint(ui.painter(), b, c, s);
                    if hit.on_hover_text("Сменить значок").clicked() {
                        self.appearance_section = 2;
                        self.panel = Panel::Appearance
                    }
                    ui.add_space(3.);
                }
                let (left, tail) = self.book.pages.split_at_mut(id);
                let (page, right) = tail.split_first_mut().unwrap();
                let catalog = relations::Catalog(left, right);
                let title = ui.add(
                    TextEdit::singleline(&mut page.title)
                        .margin(Margin::symmetric(0, 2))
                        .id_salt(("title", id))
                        .frame(false)
                        .font(bold(if narrow { 25. } else { 30. }))
                        .desired_width(f32::INFINITY)
                        .hint_text(crate::locale::tr("Без названия"))
                        .text_color(s.ink),
                );
                updated |= title.changed();
                if self.focus_title {
                    title.request_focus();
                    self.focus_title = false;
                }
                if title.lost_focus() && ui.input(|i| i.key_pressed(Key::Enter)) {
                    self.edit = true;
                    ui.memory_mut(|m| m.request_focus(Id::new(("body", id))));
                }
                if !tracker
                    && !self.edit
                    && (page.cover != 0
                        || page.background != 0
                        || page.photo.is_some()
                        || page.emoji.is_some())
                {
                    ui.add_space(2.);
                    ui.horizontal_wrapped(|ui| {
                        panels::chip(
                            ui,
                            if page.photo.is_some() {
                                "Фотография"
                            } else if page.cover != 0 {
                                panels::COVERS[page.cover]
                            } else {
                                PAPERS[page.background].0
                            },
                            s.accent,
                        );
                        panels::chip(
                            ui,
                            &format!(
                                "Слов · {}",
                                self.word_count
                                    .get_or_insert_with(|| (
                                        id,
                                        page.text.split_whitespace().count()
                                    ))
                                    .1
                            ),
                            s.muted,
                        );
                        if !page.threads.is_empty() {
                            panels::chip(
                                ui,
                                &format!("Обсуждения · {}", page.threads.len()),
                                s.accent,
                            )
                        }
                    });
                }
                ui.add_space(if tracker { 7. } else { 23. });
                if let Some(drawing) = &mut page.drawing {
                    let (dirty, remove) = drawing.show(ui, s);
                    updated |= dirty;
                    if remove {
                        page.checkpoint(journal::Revision::from(page));
                        page.drawing = None;
                        updated = true;
                    }
                }
                updated |= self.media.cards(ui, s, page, &self.path);
                if let Some(tracker) = &mut page.tracker {
                    updated |= tracker.show(ui, s, &catalog);
                } else if self.edit {
                    updated |= editor::edit(ui, s, id, &mut page.text, &mut self.insert_menu);
                } else {
                    updated |= self.blocks.render(ui, s, id, &mut page.text, &mut click);
                    let size = vec2(ui.available_width(), ui.available_height().clamp(55., 800.));
                    if ui
                        .allocate_response(size, Sense::click())
                        .on_hover_cursor(CursorIcon::Text)
                        .clicked()
                    {
                        self.edit = true;
                        ui.memory_mut(|m| m.request_focus(Id::new(("body", id))));
                    }
                }
            });
        });
        match click {
            Some(editor::Click::Run(language, code)) => self.runner.ask(language, code),
            Some(editor::Click::Link(title)) => {
                if let Some(i) = self
                    .book
                    .pages
                    .iter()
                    .position(|p| !p.deleted && p.title == title)
                {
                    self.open(i)
                } else {
                    self.status = format!("Страница «{title}» не найдена")
                }
            }
            Some(editor::Click::Toggle(i)) => {
                let text = &mut self.book.pages[id].text;
                let start = text
                    .split_inclusive('\n')
                    .take(i)
                    .map(str::len)
                    .sum::<usize>()
                    + 3;
                let next = if text.as_bytes()[start] == b'x' {
                    " "
                } else {
                    "x"
                };
                text.replace_range(start..start + 1, next);
                updated = true;
            }
            None => {}
        }
        if updated {
            blocks::propagate(&mut self.book.pages, id);
            if self.book.pages[id].tracker.is_some() {
                relations::edited(&mut self.book.pages, id);
            }
            if let Some((_, snapshot)) = self.baseline.take() {
                self.book.pages[id].checkpoint(snapshot);
                self.last_checkpoint = Some((id, Instant::now()));
            }
            self.change()
        }
    }
}

impl Client {
    fn overlay(&mut self, ctx: &Context, s: Skin) {
        if matches!(self.panel, Panel::None | Panel::Settings) {
            return;
        }
        let id = self.book.active;
        let mut visible = true;
        if matches!(self.panel, Panel::History | Panel::Comments | Panel::Links) {
            let mut changed = false;
            let name = match self.panel {
                Panel::History => "История версий",
                Panel::Links => "Ссылки",
                _ => "Комментарии",
            };
            let mut jump = None;
            let mut dismiss = false;
            Window::new(tr(name))
                .id(Id::new(("drawer", name, id)))
                .title_bar(false)
                .default_height(ctx.content_rect().height() - 110.)
                .open(&mut visible)
                .anchor(Align2::RIGHT_TOP, [-11., 56.])
                .resizable(false)
                .collapsible(false)
                .fade_in(crate::skin::duration(0.18) > 0.)
                .frame(
                    Frame::window(&ctx.style())
                        .fill(s.paper.gamma_multiply(0.99))
                        .inner_margin(16)
                        .corner_radius(12)
                        .stroke(Stroke::NONE),
                )
                .show(ctx, |ui| {
                    ui.set_width(274.);
                    let count = self.book.pages[id]
                        .threads
                        .iter()
                        .map(|t| t.messages.len())
                        .sum::<usize>();
                    let (ic, label) = match self.panel {
                        Panel::Comments => (Icon::Comment, format!("{} ({count})", tr(name))),
                        Panel::History => (Icon::History, tr(name).into()),
                        _ => (Icon::Folder, tr(name).into()),
                    };
                    dismiss = panels::heading(ui, s, ic, &label);
                    ScrollArea::vertical()
                        .max_height(ctx.content_rect().height() - 156.)
                        .show(ui, |ui| {
                            ui.set_width(274.);
                            match self.panel {
                                Panel::Comments => {
                                    changed = self.book.pages[id].comments_panel(
                                        ui,
                                        s,
                                        self.drafts.entry(id).or_default(),
                                    )
                                }
                                Panel::History => {
                                    changed = self.book.pages[id].history_panel(ui, s)
                                }
                                _ => {
                                    let page = &self.book.pages[id];
                                    for outgoing in [true, false] {
                                        ui.label(
                                            RichText::new(if outgoing {
                                                "На этой странице"
                                            } else {
                                                "Обратные ссылки"
                                            })
                                            .font(bold(15.)),
                                        );
                                        let mut count = 0;
                                        for (i, p) in self.book.pages.iter().enumerate() {
                                            if i == id || p.deleted {
                                                continue;
                                            }
                                            let (from, to) =
                                                if outgoing { (page, p) } else { (p, page) };
                                            if editor::links(&from.text).any(|l| l == to.title) {
                                                count += 1;
                                                if journal::action(ui, s, p.name(), false) {
                                                    jump = Some(i)
                                                }
                                            }
                                        }
                                        if count == 0 {
                                            ui.label(crate::locale::tr("Нет ссылок"));
                                        }
                                        ui.add_space(12.);
                                    }
                                    ui.label(
                                        "Введите [[Название страницы]], чтобы связать заметки.",
                                    );
                                }
                            }
                        });
                });
            if changed {
                relations::edited(&mut self.book.pages, self.book.active);
                self.change()
            }
            if let Some(i) = jump {
                self.open(i)
            }
            if !visible || dismiss {
                self.panel = Panel::None
            }
            return;
        }
        if self.panel == Panel::Export {
            Window::new(crate::locale::tr("Экспорт"))
                .open(&mut visible)
                .anchor(Align2::RIGHT_TOP, [-20., 122.])
                .fade_in(crate::skin::duration(0.18) > 0.)
                .resizable(false)
                .collapsible(false)
                .frame(
                    Frame::window(&ctx.style())
                        .fill(s.paper)
                        .inner_margin(16)
                        .corner_radius(12)
                        .stroke(Stroke::NONE),
                )
                .show(ctx, |ui| {
                    ui.set_width(300.);
                    let dir = self.path.parent().unwrap().join("Exports");
                    for (ext, label) in [
                        ("md", "Markdown"),
                        ("csv", "CSV"),
                        ("json", "JSON"),
                        ("xlsx", "Excel"),
                        ("skaldadb.zip", "Пакет Skalda"),
                    ] {
                        if ext != "md" && self.book.pages[id].tracker.is_none() {
                            continue;
                        }
                        if journal::action(ui, s, label, false) {
                            self.status = match transfer::export(&self.book.pages[id], &dir, ext) {
                                Ok(p) => format!("Сохранено в {p}"),
                                Err(e) => e.to_string(),
                            };
                        }
                    }
                    if journal::action(ui, s, "Открыть папку", true) {
                        let _ = std::fs::create_dir_all(&dir);
                        let _ = std::process::Command::new("explorer.exe").arg(dir).spawn();
                    }
                });
            if !visible {
                self.panel = Panel::None
            }
            return;
        }
        let appearance = self.panel == Panel::Appearance;
        let title = match self.panel {
            Panel::Appearance => "Оформление страницы",
            Panel::Actions => "Страница",
            Panel::Templates => "Шаблоны",
            _ => "Настройки",
        };
        let tools = Window::new(tr(title))
            .title_bar(false)
            .default_width(if appearance { 274. } else { 300. })
            .open(&mut visible)
            .fade_in(crate::skin::duration(0.18) > 0.)
            .fade_out(false)
            .id(Id::new(("tools", title)))
            .auto_sized()
            .collapsible(false)
            .resizable(false)
            .anchor(Align2::RIGHT_TOP, [-21., 116.])
            .frame(
                Frame::window(&ctx.style())
                    .fill(s.paper)
                    .inner_margin(if appearance {
                        Margin::symmetric(16, 12)
                    } else {
                        Margin::same(16)
                    })
                    .corner_radius(12)
                    .stroke(Stroke::NONE),
            );
        let mut content = |ui: &mut Ui| {
            ui.set_width(if appearance { 274. } else { 300. });
            if panels::heading(
                ui,
                s,
                if appearance {
                    Icon::Palette
                } else if self.panel == Panel::Templates {
                    Icon::Templates
                } else {
                    Icon::Doc
                },
                tr(title),
            ) {
                self.panel = Panel::None;
                return;
            }
            if self.panel == Panel::Templates {
                for (name, body, cover) in [
                    ("План на день", "## Главное\n- [ ] \n\n## Заметки\n", 2),
                    (
                        "Встреча",
                        "## Участники\n\n## Повестка\n- \n\n## Решения\n- [ ] ",
                        1,
                    ),
                    (
                        "Проект",
                        "## Цель\n\n## Этапы\n| Этап | Ответственный | Срок |\n| --- | --- | --- |\n| | | |\n\n## Дальше\n- [ ] ",
                        3,
                    ),
                    ("Книга", "## Автор\n\n## Цитаты\n> \n\n## Мысли\n", 0),
                ] {
                    if journal::action(ui, s, name, false) {
                        self.create(false);
                        let p = &mut self.book.pages[self.book.active];
                        p.title = name.into();
                        p.text = body.into();
                        p.cover = cover;
                        self.edit = false;
                        self.focus_title = false;
                        self.panel = Panel::None
                    }
                    ui.add_space(4.);
                }
                return;
            }
            if appearance {
                self.appearance(ui, s);
                return;
            }
            {
                {
                    if journal::action(
                        ui,
                        s,
                        if self.book.pages[id].tracker.is_some() {
                            "Новая задача"
                        } else if self.edit {
                            "Просмотреть   Ctrl+E"
                        } else {
                            "Редактировать   Ctrl+E"
                        },
                        false,
                    ) {
                        if let Some(t) = &mut self.book.pages[id].tracker {
                            t.add(chrono::Local::now().date_naive());
                            self.change()
                        } else {
                            self.edit ^= true
                        }
                        self.panel = Panel::None
                    }
                    if journal::action(ui, s, "Ссылки", false) {
                        self.panel = Panel::Links
                    }
                }
                let labels = {
                    vec![
                        "Новая вложенная страница",
                        "Создать трекер задач",
                        "Скопировать как Markdown",
                        "Экспорт",
                        "Дублировать",
                        "Из шаблона",
                        if self.book.pages[id].drawing.is_some() {
                            "Дублировать рисунок в заметку"
                        } else {
                            "Добавить рисунок"
                        },
                        "В корзину",
                    ]
                };
                for (i, label) in labels.iter().enumerate() {
                    let b = ui.available_rect_before_wrap();
                    let b = r(b.left(), b.top(), 300., 36.);
                    s.raised(ui.painter(), b, s.plate);
                    if s.button(ui, b, label, label, false) {
                        if i == 3 {
                            self.panel = Panel::Export;
                        } else if i == 5 {
                            self.panel = Panel::Templates;
                        } else {
                            match i {
                                0 => self.create(true),
                                1 => {
                                    self.create(false);
                                    self.edit = false;
                                    self.book.pages[self.book.active].tracker =
                                        Some(tasks::Tracker::new(false));
                                }
                                2 => {
                                    let page = &self.book.pages[id];
                                    ctx.copy_text(format!(
                                        "# {}\n\n{}",
                                        page.name(),
                                        page.tracker
                                            .as_ref()
                                            .map(|t| t.markdown())
                                            .unwrap_or_else(|| page.text.clone())
                                    ))
                                }
                                4 => {
                                    let mut p = self.book.pages[id].clone();
                                    p.title = format!("{} · копия", p.name());
                                    if let Some(t) = &mut p.tracker {
                                        let old = std::mem::replace(&mut t.key, relations::uid());
                                        t.schema.mirrors.clear();
                                        let remap: std::collections::HashMap<_, _> = t
                                            .tasks
                                            .iter_mut()
                                            .map(|row| {
                                                let previous = std::mem::replace(
                                                    &mut row.key,
                                                    relations::uid(),
                                                );
                                                (previous, row.key.clone())
                                            })
                                            .collect();
                                        for (name, target) in &mut t.schema.targets {
                                            if *target == old {
                                                *target = t.key.clone();
                                                for row in &mut t.tasks {
                                                    for key in row
                                                        .links
                                                        .get_mut(name)
                                                        .into_iter()
                                                        .flatten()
                                                    {
                                                        if let Some(new) = remap.get(key) {
                                                            key.clone_from(new)
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                    p.threads.clear();
                                    p.history.clear();
                                    p.position = None;
                                    p.favorite = false;
                                    let new = self.book.pages.len();
                                    self.book.pages.push(p);
                                    relations::refresh(&mut self.book.pages);
                                    self.open(new)
                                }
                                6 => {
                                    if let Some(d) = self.book.pages[id].drawing.clone() {
                                        self.create(false);
                                        self.book.pages[self.book.active].drawing = Some(d)
                                    } else {
                                        self.book.pages[id].drawing = Some(Default::default());
                                        self.change()
                                    }
                                }
                                _ => self.close(id, true),
                            }
                            self.panel = Panel::None;
                        }
                    }
                }
            }
        };
        tools.show(ctx, |ui| {
            ui.set_width(if appearance { 274. } else { 300. });
            ScrollArea::vertical()
                .max_height(ctx.content_rect().height() - 162.)
                .show(ui, &mut content);
        });
        if !visible {
            self.panel = Panel::None
        }
    }
    fn capture(&mut self, ctx: &Context) {
        let Some(dir) = self.shots.clone() else {
            return;
        };
        let names = [
            "home",
            "settings",
            "cover",
            "editor",
            "favorites",
            "compact",
            "overflow",
            "trash",
            "table",
            "board",
            "calendar",
            "task",
            "search",
            "folded",
            "recent",
            "comments",
            "history",
            "links",
            "blocks",
            "slash",
            "gallery",
            "list",
            "timeline",
            "filter",
            "export",
            "properties",
            "fields",
            "photo",
            "assets",
            "actions",
            "templates",
            "drawing",
            "formula",
            "notice",
            "code",
            "confirm",
            "output",
            "relations",
            "relationedit",
            "relationadd",
            "grouped",
            "blockmenu",
            "columns",
            "blockedit",
            "english",
            "spanish",
            "german",
            "french",
            "italian",
            "portuguese",
            "turkish",
            "chinese",
            "japanese",
            "korean",
            "arabic",
            "en-table",
            "en-actions",
            "en-editor",
            "install",
            "uninstall",
            "sharing",
            "fulltext",
            "network",
            "longpage",
            "doc",
            "rest",
            "manytabs",
            "overlays",
            "p2p",
            "small850",
            "appearance",
        ];
        if let Some(scene) = &self.live_scene {
            if self.frame != 0 {
                return;
            }
            let dark = scene.starts_with("dark-");
            let Some(i) = names
                .iter()
                .position(|&n| n == scene.trim_start_matches("dark-"))
            else {
                ctx.send_viewport_cmd(ViewportCommand::Close);
                return;
            };
            self.frame = 12 * (i + usize::from(dark) * names.len());
        }
        let index = self.frame / 12;
        if index >= names.len() * 2 {
            ctx.send_viewport_cmd(ViewportCommand::Close);
            return;
        }
        if self.frame % 12 == 0 {
            self.tree = None;
            self.word_count = None;
            ctx.memory_mut(|m| m.surrender_focus(m.focused().unwrap_or(Id::NULL)));
            self.focus_title = false;
            self.reveal = true;
            self.folded.clear();
            self.query.clear();
            self.status.clear();
            self.sharing = Default::default();
            self.installer = None;
            self.runner = Default::default();
            self.index = None;
            self.book = Book::default();
            self.book.dark = index >= names.len();
            self.panel = Panel::None;
            self.mode = 0;
            self.compact = false;
            self.edit = false;
            self.first = 0;
            self.insert_menu = false;
            self.last_checkpoint = None;
            self.book.pages[0].favorite = true;
            match index % names.len() {
                1 => self.panel = Panel::Settings,
                2 => self.panel = Panel::Appearance,
                3 => {
                    self.open(2);
                    self.edit = true
                }
                4 => self.mode = 1,
                5 => self.compact = true,
                6 => {
                    for i in 1..=12 {
                        self.book.create(None);
                        self.book.pages[self.book.active].title = format!("Проект {i}");
                    }
                }
                8..=11 => {
                    self.open(4);
                    let tracker = self.book.pages[4].tracker.as_mut().unwrap();
                    tracker.view = (index % names.len() - 8) % 3;
                    if index % names.len() == 11 {
                        tracker.add(chrono::Local::now().date_naive())
                    }
                }
                15 => {
                    self.open(2);
                    let mut t = journal::Thread::default();
                    t.messages.push(journal::Message {
                        author: "Мария".into(),
                        stamp: "Сегодня  ·  10:15".into(),
                        body: "Дополнить план примерами к встрече.".into(),
                    });
                    self.book.pages[2].threads.push(t);
                    self.panel = Panel::Comments;
                }
                16 => {
                    self.open(2);
                    self.book.pages[2]
                        .checkpoint(journal::Revision::from(&Book::default().pages[2]));
                    self.panel = Panel::History;
                }
                17 => {
                    self.open(2);
                    self.book.pages[2].text.push_str("\n[[Идеи]]");
                    self.book.pages[0].text.push_str("\n[[План на неделю]]");
                    self.panel = Panel::Links;
                }
                18 => {
                    self.open(2);
                    self.book.pages[2].text="## Подготовка\n**Первый этап** и *материалы* для встречи.\n! Уточните сроки до пятницы.\n- [ ] Проверить список\n- [x] Согласовать время\n\n| Проект | Этап |\n| --- | --- |\n| Skalda | Обсуждение |\n| Сайт | Запуск |\n\nСм. [[Идеи]]".into();
                }
                19 => {
                    self.open(2);
                    self.edit = true;
                    self.insert_menu = true;
                }
                63 => {
                    self.open(2);
                    self.book.pages[2].text = (1..=2000)
                        .map(|i| {
                            if i % 10 == 1 {
                                format!("## Раздел {}", i / 10 + 1)
                            } else {
                                format!("- [ ] Пункт плана {i}")
                            }
                        })
                        .collect::<Vec<_>>()
                        .join("\n");
                }
                62 => {
                    self.sharing.visible = true;
                    self.sharing.mode = 1;
                }
                61 => {
                    self.query = "зада".into();
                    self.book.pages[1].text = "Задачи на неделю и приглашения".into();
                    self.book.pages[2].text = "Обсудить задачи с командой".into();
                }
                60 => self.sharing.visible = true,
                58 | 59 => {
                    let mut setup = setup::Setup::new(index % names.len() == 59);
                    setup.dark = self.book.dark;
                    self.installer = Some(setup)
                }
                55..=57 => {
                    self.book.language = 1;
                    match index % names.len() {
                        55 => self.open(4),
                        56 => self.panel = Panel::Actions,
                        _ => {
                            self.open(2);
                            self.edit = true;
                            self.insert_menu = true
                        }
                    }
                }
                44..=54 => {
                    self.book.language = index % names.len() - 43;
                    self.panel = Panel::Settings;
                }
                41..=43 => {
                    self.open(2);
                    self.book.pages[2].text="[toc]\n## План исследования\n::: Собрать данные || Проверить результат\n## Расчёты\n$$ a^2 + b^2 = c^2 $$\n<!--sync:demo--> Встреча по четвергам в 11:00".into();
                    if index % names.len() == 41 {
                        self.blocks.selected = Some((2, 1))
                    }
                    if index % names.len() == 43 {
                        self.blocks.editing = Some((2, 1))
                    }
                }
                40 => {
                    self.open(4);
                    self.book.pages[4].tracker.as_mut().unwrap().group = "Статус".into();
                }
                37..=39 => {
                    self.open(4);
                    let mut db = tasks::Tracker::new(true);
                    db.fields = vec!["Часы".into()];
                    for (i, t) in db.tasks.iter_mut().enumerate() {
                        t.fields.insert("Часы".into(), (i + 2).to_string());
                    }
                    let tr = self.book.pages[4].tracker.as_mut().unwrap();
                    tr.fields = vec!["Работы".into(), "Всего часов".into()];
                    tr.schema.targets.insert("Работы".into(), db.key.clone());
                    tr.schema.rollups.insert(
                        "Всего часов".into(),
                        relations::Rollup {
                            via: "Работы".into(),
                            column: "Часы".into(),
                            op: "sum".into(),
                        },
                    );
                    for (i, t) in tr.tasks.iter_mut().enumerate() {
                        t.name = format!("Проект {}", i + 1);
                        t.links.insert(
                            "Работы".into(),
                            vec![db.tasks[i].key.clone(), db.tasks[(i + 1) % 6].key.clone()],
                        );
                    }
                    self.book.pages.push(model::Page {
                        title: "Рабочие часы".into(),
                        tracker: Some(db),
                        ..Default::default()
                    });
                    relations::refresh(&mut self.book.pages);
                    let tr = self.book.pages[4].tracker.as_mut().unwrap();
                    if index % names.len() == 38 {
                        tr.inspect(0)
                    }
                    if index % names.len() == 39 {
                        tr.options = true;
                        tr.relation_draft.expanded = true;
                        tr.relation_draft.mirror = true;
                    }
                }
                34..=36 => {
                    self.open(2);
                    let code = "const hours = [8, 8, 9, 8, 9];\nconst total = hours.reduce((a, b) => a + b, 0);\nconsole.log('Сумма за неделю  ', total);";
                    self.book.pages[2].text =
                        format!("## Рабочие часы\n\x60\x60\x60javascript\n{code}\n\x60\x60\x60");
                    match index % names.len() {
                        35 => self.runner.ask("javascript".into(), code.into()),
                        36 => self.runner.demo(),
                        _ => {}
                    }
                }
                33 => {
                    self.status = "Резервная копия сохранена в папке Backups.".into();
                }
                32 => {
                    self.open(4);
                    let tr = self.book.pages[4].tracker.as_mut().unwrap();
                    tr.options = true;
                    tr.fields = vec!["Часы".into(), "Стоимость".into()];
                    tr.formulas
                        .insert("Стоимость".into(), "prop(\"Часы\") * 1200".into());
                    for (n, t) in tr.tasks.iter_mut().enumerate() {
                        t.fields.insert("Часы".into(), (n + 1).to_string());
                    }
                    tr.recalculate();
                }
                31 => {
                    self.open(2);
                    self.book.pages[2].drawing = Some(ink::Drawing::sample());
                }
                29 => self.panel = Panel::Actions,
                30 => self.panel = Panel::Templates,
                27 | 28 => {
                    self.open(2);
                    let p = &mut self.book.pages[2];
                    let sample = dir.join("landscape.png");
                    if !sample.exists() {
                        let raw = skalda_render::cover_rgba(
                            1600,
                            480,
                            [
                                [60, 78, 101],
                                [140, 150, 180],
                                [240, 198, 168],
                                [113, 111, 135],
                                [55, 69, 101],
                                [253, 234, 216],
                            ],
                            2,
                        )
                        .unwrap();
                        let _ =
                            image::save_buffer(&sample, &raw, 1600, 480, image::ColorType::Rgba8);
                    }
                    if let Ok(asset) = media::Asset::store(&sample, &self.path) {
                        p.assets.push(asset);
                        if index % names.len() == 27 {
                            p.photo = Some(0)
                        }
                    }
                }
                24 => {
                    self.open(4);
                    self.panel = Panel::Export;
                }
                25 | 26 => {
                    self.open(4);
                    let tr = self.book.pages[4].tracker.as_mut().unwrap();
                    tr.fields = vec!["Приоритет".into(), "Оценка".into()];
                    for (j, t) in tr.tasks.iter_mut().enumerate() {
                        t.fields.insert(
                            "Приоритет".into(),
                            ["Высокий", "Средний", "Низкий"][j % 3].into(),
                        );
                        t.fields.insert("Оценка".into(), (j + 2).to_string());
                    }
                    if index % names.len() == 26 {
                        tr.add(chrono::Local::now().date_naive());
                    }
                }
                20..=23 => {
                    self.open(4);
                    let tracker = self.book.pages[4].tracker.as_mut().unwrap();
                    let i = index % names.len();
                    if i == 23 {
                        tracker.options = true
                    } else {
                        tracker.view = i - 17
                    }
                }
                12 => self.query = "план".into(),
                13 => {
                    self.folded.insert(1);
                }
                14 => {
                    self.open(2);
                    self.open(1);
                    self.mode = 2
                }
                7 => {
                    self.book.close(1, true);
                    self.mode = 3
                }
                _ => {}
            }
            let scene = names[index % names.len()];
            self.appearance_section = 0;
            self.force_bar = scene == "doc";
            if matches!(
                scene,
                "doc"
                    | "rest"
                    | "manytabs"
                    | "overlays"
                    | "p2p"
                    | "small850"
                    | "appearance"
                    | "compact"
                    | "settings"
                    | "board"
            ) {
                let pages = &mut self.book.pages;
                pages[1].title = "Идеи и заметки".into();
                pages[1].background = 9;
                pages[2].title = "Примеры Skalda".into();
                pages[2].position = Some(1);
                pages[0].position = Some(0);
                pages[1].emoji = Some('🌿');
                pages[3].emoji = Some('🌸');
                pages[0].text="Канонический эталон **4A «Шёлковый Каскад»**: полупрозрачный Mica-слой L0 мягко пропускает обои, активная вкладка бесшовно перетекает в обложку без ступеньки на левом краю, а плотный лист хлопковой бумаги заметно парит над столом и обложкой.

## Контрольный список эталона
- [x] Единые скругления по видам элементов: 12 px / 10 px / 6 px
- [x] Бесшовная плоскость «активная вкладка + обложка» и ровная стена Tab 0
- [x] Панель действий на обложке появляется плавно строго по hover
- [ ] Сравнить живую сборку Rust со скринами этого эталона 1-в-1

> Используйте Ctrl+P, чтобы найти заметку в рабочем пространстве.".into();

                pages[3].title = "Личный дневник".into();
                pages[3].background = 4;
                pages[3].cover = 0;
                pages[4].background = 2;
                if scene == "board" || scene == "overlays" {
                    pages[4].favorite = true;
                    pages[4].tracker.as_mut().unwrap().demo_board()
                }
                pages[4].cover = if scene == "board" { 0 } else { 3 };
                for (order, i) in [1, 4, 3].into_iter().enumerate() {
                    pages[i].parent = Some(2);
                    pages[i].position = Some(order)
                }
                pages.push(model::Page {
                    title: "Архив встреч".into(),
                    ..Default::default()
                });
                self.book.tabs = vec![0, 1, 4, 3];
                if scene == "small850" {
                    self.book.tabs.pop();
                }
                if scene == "manytabs" {
                    self.book.tabs.push(5);
                    for k in 1..=6 {
                        self.book.tabs.push(pages.len());
                        pages.push(model::Page {
                            title: format!("Проект {k}"),
                            parent: Some(5),
                            ..Default::default()
                        });
                    }
                    self.folded.insert(5);
                }
                if scene == "appearance" {
                    self.panel = Panel::Appearance;
                }
                if scene == "overlays" {
                    self.query = "Каскад".into();
                    pages[0].threads.push(journal::Thread{messages:vec![journal::Message{author:"Саша".into(),stamp:"17:04".into(),body:"Берём 4A как эталон — сравниваем живой Rust-рендер с этим макетом бок о бок.".into()},journal::Message{author:"Мария".into(),stamp:"17:07".into(),body:"Проверю обе темы и узкое окно.".into()}],..Default::default()});
                    self.panel = Panel::Comments;
                }
                if scene == "p2p" {
                    self.sharing.preview();
                    pages[0].text = pages[0].text.replace(
                        "## Контрольный",
                        "> Алексей · Предлагаю обсудить итоги на встрече.\n\n## Контрольный",
                    );
                }
            }
        }
        if self.frame % 12 == 7 {
            ctx.send_viewport_cmd(ViewportCommand::Screenshot(Default::default()))
        }
        ctx.input(|i| {
            for e in &i.events {
                if let Event::Screenshot { image, .. } = e {
                    let data: Vec<_> = image.pixels.iter().flat_map(|p| p.to_array()).collect();
                    let name = format!(
                        "{}{}.png",
                        if self.book.dark { "dark-" } else { "" },
                        names[index % names.len()]
                    );
                    image::save_buffer(
                        dir.join(name),
                        &data,
                        image.width() as u32,
                        image.height() as u32,
                        image::ColorType::Rgba8,
                    )
                    .unwrap();
                }
            }
        });
        self.frame += 1;
        ctx.request_repaint();
    }
}
impl Client {
    fn draw(&mut self, ctx: &Context) {
        self.capture(ctx);
        locale::select(self.book.language);
        if let Some(setup) = self.installer.as_mut() {
            setup.show(ctx, true);
            return;
        }
        self.shortcuts(ctx);
        let active_at_start = self.book.active;
        let s = Skin::new(self.book.dark, self.book.accent);
        let mut v = if s.dark {
            Visuals::dark()
        } else {
            Visuals::light()
        };
        v.override_text_color = Some(s.ink);
        v.widgets.active.bg_fill = s.accent;
        v.widgets.inactive.bg_fill = s.plate;
        for w in [
            &mut v.widgets.inactive,
            &mut v.widgets.hovered,
            &mut v.widgets.active,
            &mut v.widgets.open,
        ] {
            w.corner_radius = CornerRadius::same(R_CONTROL);
            w.expansion = 0.;
            w.bg_stroke = Stroke::NONE;
            w.fg_stroke = Stroke::new(1.4_f32, s.ink);
        }
        v.widgets.inactive.weak_bg_fill = s.plate;
        v.widgets.hovered.weak_bg_fill = tint(s.plate, s.accent, 0.12);
        v.widgets.active.weak_bg_fill = s.active;
        v.widgets.open.weak_bg_fill = s.active;
        v.selection.bg_fill = s.active;
        v.selection.stroke = Stroke::new(1.5_f32, s.accent);
        v.extreme_bg_color = s.plate;
        v.window_stroke = Stroke::NONE;
        v.window_corner_radius = CornerRadius::same(12);
        v.window_fill = s.elev;
        v.window_shadow = epaint::Shadow {
            offset: [0, 16],
            blur: 48,
            spread: 0,
            color: if s.dark {
                alpha(0, 0.65)
            } else {
                alpha(0x281910, 0.32)
            },
        };
        ctx.style_mut(|v| {
            v.animation_time = duration(0.18);
            v.text_styles.insert(TextStyle::Heading, bold(14.));
        });
        ctx.set_visuals(v);
        CentralPanel::default()
            .frame(Frame::NONE.fill(if self.book.matte {
                s.base
            } else {
                self.materials.base(s)
            }))
            .show(ctx, |ui| {
                let b = ui.max_rect();
                let (w, h) = (b.width(), b.height());
                let side = ctx
                    .animate_value_with_time(
                        Id::new("sidebar-width"),
                        if self.compact {
                            68.
                        } else if w <= 960. {
                            240.
                        } else {
                            276.
                        },
                        if self.motion { 0.2 } else { 0. },
                    )
                    .round();
                let p = ui.painter().clone();
                let grab = ui.allocate_rect(r(0., 0., w - 126., 56.), Sense::click_and_drag());
                if grab.drag_started() {
                    ctx.send_viewport_cmd(ViewportCommand::StartDrag)
                }
                let maximize = ViewportCommand::Maximized(
                    !ctx.input(|i| i.viewport().maximized.unwrap_or(false)),
                );
                if grab.double_clicked() {
                    ctx.send_viewport_cmd(maximize.clone())
                }
                let narrow = w <= 960.;
                let bw = if narrow { 112. } else { 184. };
                let slots = s.plate_group(&p, r(w - 21. - bw, 15., bw, 40.), false);
                for (i, (ic, tip)) in [
                    (Icon::Undo, "Отменить"),
                    (Icon::Redo, "Повторить"),
                    (Icon::Min, "Свернуть"),
                    (Icon::Max, "Развернуть"),
                    (Icon::Close, "Закрыть"),
                ]
                .into_iter()
                .enumerate()
                .skip(if narrow { 2 } else { 0 })
                {
                    if s.glyph(ui, slots(if narrow { i - 2 } else { i }), ic, tip, false)
                        .clicked()
                    {
                        if i < 2 {
                            let id = self.book.active;
                            let text = &mut self.book.pages[id].text;
                            let changed = if self.edit {
                                editor::history(ctx, id, text, i == 1)
                            } else {
                                self.blocks.history(id, text, i == 1)
                            };
                            if changed {
                                blocks::propagate(&mut self.book.pages, id);
                                self.change()
                            }
                        } else {
                            ctx.send_viewport_cmd(match i {
                                2 => ViewportCommand::Minimized(true),
                                3 => maximize.clone(),
                                _ => ViewportCommand::Close,
                            })
                        }
                    }
                }
                let results = !self.query.is_empty() && self.mode != 3;
                if !results {
                    self.sidebar(ui, s, side, h);
                }
                self.document(ui, s, r(side, 60., w - side - 10., h - 70.));
                if results {
                    self.sidebar(ui, s, side, h);
                }
                if !ctx.input(|i| i.viewport().maximized.unwrap_or(false)) {
                    use ResizeDirection::*;
                    for (n, (area, direction, cursor)) in [
                        (r(8., 0., w - 16., 5.), North, CursorIcon::ResizeVertical),
                        (
                            r(8., h - 5., w - 16., 5.),
                            South,
                            CursorIcon::ResizeVertical,
                        ),
                        (r(0., 8., 5., h - 16.), West, CursorIcon::ResizeHorizontal),
                        (
                            r(w - 5., 8., 5., h - 16.),
                            East,
                            CursorIcon::ResizeHorizontal,
                        ),
                        (r(0., 0., 8., 8.), NorthWest, CursorIcon::ResizeNwSe),
                        (r(w - 8., 0., 8., 8.), NorthEast, CursorIcon::ResizeNeSw),
                        (r(0., h - 8., 8., 8.), SouthWest, CursorIcon::ResizeNeSw),
                        (r(w - 8., h - 8., 8., 8.), SouthEast, CursorIcon::ResizeNwSe),
                    ]
                    .into_iter()
                    .enumerate()
                    {
                        if ui
                            .interact(area, Id::new(("resize", n)), Sense::drag())
                            .on_hover_cursor(cursor)
                            .drag_started()
                        {
                            ctx.send_viewport_cmd(ViewportCommand::BeginResize(direction));
                        }
                    }
                }
            });
        if self.book.active != active_at_start {
            ctx.request_repaint();
        }
        if self.sharing.tick(&mut self.book, ctx) {
            self.change();
            ctx.request_repaint()
        }
        if self.panel != Panel::None {
            self.sharing.visible = false;
        }
        self.sharing.show(ctx, s, &self.book);
        self.overlay(ctx, s);
        self.runner.show(ctx, s);
        if self
            .dirty
            .is_some_and(|t| t.elapsed() > Duration::from_millis(450))
        {
            self.save()
        }
        if self.dirty.is_some() {
            ctx.request_repaint_after(Duration::from_millis(500))
        }
        if !self.status.is_empty() {
            Window::new(crate::locale::tr("Сообщение"))
                .fade_in(crate::skin::duration(0.18) > 0.)
                .fade_out(false)
                .collapsible(false)
                .resizable(false)
                .frame(
                    Frame::window(&ctx.style())
                        .fill(s.paper)
                        .inner_margin(16)
                        .corner_radius(12)
                        .stroke(Stroke::NONE),
                )
                .anchor(Align2::CENTER_CENTER, Vec2::ZERO)
                .show(ctx, |ui| {
                    ui.set_width(380.);
                    ui.label(&self.status);
                    ui.add_space(8.);
                    if journal::action(ui, s, "Закрыть", true) {
                        self.status.clear();
                    }
                });
        }
        if ctx.input(|i| i.viewport().close_requested()) {
            self.save();
            if self.dirty.is_some() && self.shots.is_none() {
                ctx.send_viewport_cmd(ViewportCommand::CancelClose)
            }
        }
    }
}
impl eframe::App for Client {
    fn clear_color(&self, _: &Visuals) -> [f32; 4] {
        [0.; 4]
    }
    fn update(&mut self, ctx: &Context, frame: &mut eframe::Frame) {
        if self.book.system_theme
            && let Some(theme) = ctx.system_theme()
        {
            self.book.dark = theme == Theme::Dark;
        }
        if self.shots.is_none() || self.live_scene.is_some() {
            // DWMSBT_TRANSIENTWINDOW blurs live content behind the window. Mica samples only wallpaper.
            let mode = if self.book.matte {
                1
            } else if self.book.mica {
                4
            } else {
                3
            };
            let dark = self.book.dark;
            if self.materials.backdrop.map(|(d, m, _)| (d, m)) != Some((dark, mode)) {
                self.materials.backdrop = Some((dark, mode, material::backdrop(frame, dark, mode)));
                ctx.request_repaint();
            }
        }
        self.draw(ctx)
    }
    fn on_exit(&mut self, _: Option<&eframe::glow::Context>) {
        self.sharing.finish();
        self.save()
    }
}
fn run() -> Result<(), Box<dyn std::error::Error>> {
    if setup::start()? {
        return Ok(());
    }
    let (path, lock) = model::workspace()?;
    if std::env::var_os("SKALDA_RUST_HOME").is_none()
        && !path.try_exists()?
        && let Some(base) = path.parent().and_then(|d| d.parent())
    {
        model::migrate(base, &path)?;
    }
    let book = Book::read(&path)?;
    let mut viewport = ViewportBuilder::default()
        .with_inner_size(if std::env::var_os("SKALDA_RUST_SMALL").is_some() {
            [850., 600.]
        } else {
            [1376., 856.]
        })
        .with_min_inner_size([850., 540.])
        .with_transparent(
            std::env::var_os("SKALDA_RUST_SHOTS").is_none()
                || std::env::var_os("SKALDA_RUST_SCENE").is_some(),
        )
        .with_decorations(false)
        .with_resizable(true);
    if let Ok(img) = image::load_from_memory(include_bytes!(
        "../../../src/Skalda.UI.WinUI/Assets/Skalda.ico"
    )) {
        let img = img.into_rgba8();
        viewport = viewport.with_icon(IconData {
            width: img.width(),
            height: img.height(),
            rgba: img.into_raw(),
        });
    }
    let options = eframe::NativeOptions {
        viewport,
        ..Default::default()
    };
    eframe::run_native(
        "Skalda · Rust",
        options,
        Box::new(move |cc| {
            skin::fonts(&cc.egui_ctx);
            Ok(Box::new(Client::new(book, path, lock)))
        }),
    )?;
    Ok(())
}
fn main() {
    if let Err(e) = run() {
        #[link(name = "user32")]
        unsafe extern "system" {
            fn MessageBoxW(hwnd: usize, text: *const u16, title: *const u16, flags: u32) -> i32;
        }
        let message: Vec<u16> = format!("Не удалось открыть Skalda.\n{e}\0")
            .encode_utf16()
            .collect();
        let title: Vec<u16> = "Skalda\0".encode_utf16().collect();
        unsafe {
            MessageBoxW(0, message.as_ptr(), title.as_ptr(), 16);
        }
    }
}

#[cfg(test)]
mod interaction {
    use super::*;
    fn frame(ctx: &Context, app: &mut Client, events: Vec<Event>) {
        let input = RawInput {
            screen_rect: Some(r(0., 0., 1376., 856.)),
            events,
            ..Default::default()
        };
        let _ = ctx.run(input, |ctx| app.draw(ctx));
    }
    fn click(ctx: &Context, app: &mut Client, x: f32, y: f32) {
        let pos = pos2(x, y);
        frame(ctx, app, vec![Event::PointerMoved(pos)]);
        for pressed in [true, false] {
            frame(
                ctx,
                app,
                vec![Event::PointerButton {
                    pos,
                    button: PointerButton::Primary,
                    pressed,
                    modifiers: Default::default(),
                }],
            )
        }
        frame(ctx, app, vec![]);
    }
    fn test_client(ctx: &Context) -> Client {
        skin::fonts(ctx);
        let mut app = Client::new(
            Book::default(),
            std::env::temp_dir().join(format!(
                "skalda-qa-{}-{}.json",
                std::process::id(),
                relations::uid()
            )),
            std::fs::File::open(std::env::current_exe().unwrap()).unwrap(),
        );
        app.shots = None;
        app
    }
    #[test]
    fn search_keeps_focus() {
        let ctx = Context::default();
        let mut app = test_client(&ctx);
        for _ in 0..3 {
            frame(&ctx, &mut app, vec![]);
        }
        click(&ctx, &mut app, 84., 77.);
        for c in ["И", "д", "е", "и"] {
            frame(&ctx, &mut app, vec![Event::Text(c.into())]);
            frame(&ctx, &mut app, vec![]);
        }
        assert_eq!(app.query, "Идеи");
        frame(
            &ctx,
            &mut app,
            vec![Event::Key {
                key: Key::Enter,
                physical_key: None,
                pressed: true,
                repeat: false,
                modifiers: Default::default(),
            }],
        );
        assert_eq!(app.book.active, 1);
        assert!(app.query.is_empty());
    }
    #[test]
    fn search_result_does_not_create_child() {
        let ctx = Context::default();
        let mut app = test_client(&ctx);
        app.query = "Идеи".into();
        for _ in 0..3 {
            frame(&ctx, &mut app, vec![]);
        }
        click(&ctx, &mut app, 41., 172.);
        assert_eq!(app.book.pages.len(), 5);
        assert_eq!(app.book.active, 1);
        assert!(app.query.is_empty());
    }
    #[test]
    fn comment_menu_can_reply_and_resolve() {
        let ctx = Context::default();
        let mut app = test_client(&ctx);
        app.panel = Panel::Comments;
        let mut thread = journal::Thread::default();
        thread.reply("Вопрос");
        app.book.pages[0].threads.push(thread);
        for _ in 0..6 {
            frame(&ctx, &mut app, vec![]);
        }
        for cmd in ["Ответить", "Завершить обсуждение"] {
            click(&ctx, &mut app, 1315., 130.);
            for _ in 0..4 {
                frame(&ctx, &mut app, vec![]);
            }
            let out = ctx.run(
                RawInput {
                    screen_rect: Some(r(0., 0., 1376., 856.)),
                    ..Default::default()
                },
                |ctx| app.draw(ctx),
            );
            let mut labels = vec![];
            for item in out.shapes {
                if let Shape::Text(t) = item.shape {
                    labels.push((t.galley.text().to_owned(), t.pos + t.galley.size() / 2.));
                }
            }
            let pos = labels
                .iter()
                .find(|(t, _)| t == cmd)
                .unwrap_or_else(|| panic!("missing {cmd}: {labels:?}"))
                .1;
            click(&ctx, &mut app, pos.x, pos.y);
            if cmd == "Ответить" {
                assert_eq!(app.drafts[&0].reply, Some(0));
                frame(&ctx, &mut app, vec![Event::Text("Ответ".into())]);
                assert_eq!(app.drafts[&0].text, "Ответ");
            } else {
                assert!(app.book.pages[0].threads[0].resolved);
            }
        }
    }
    #[test]
    fn drag_and_load_test() {
        let ctx = Context::default();
        skin::fonts(&ctx);
        let mut app = Client::new(
            Book::default(),
            std::env::temp_dir().join("skalda-harness.json"),
            std::fs::File::open(std::env::current_exe().unwrap()).unwrap(),
        );
        app.shots = None;
        let a = pos2(84., 174.);
        let b = pos2(84., 210.);
        let mouse = |pos, pressed| Event::PointerButton {
            pos,
            button: PointerButton::Primary,
            pressed,
            modifiers: Default::default(),
        };
        for events in [
            vec![],
            vec![Event::PointerMoved(a)],
            vec![mouse(a, true)],
            vec![Event::PointerMoved(pos2(84., 186.))],
            vec![Event::PointerMoved(b)],
            vec![mouse(b, false)],
            vec![],
        ] {
            frame(&ctx, &mut app, events)
        }
        assert_eq!(app.book.pages[0].parent, Some(1));
        if let Some(seed) = std::env::var_os("SKALDA_RUST_SEED") {
            let start = Instant::now();
            let pages = crate::import::read(&PathBuf::from(seed)).unwrap();
            println!("read: {:?}", start.elapsed());
            let target = pages.iter().position(|p| p.tracker.is_some()).unwrap();
            app.book.pages = pages;
            app.book.tabs = vec![target];
            app.open(target);
            frame(&ctx, &mut app, vec![]);
            let mut times = vec![];
            for n in 0..120 {
                let start = Instant::now();
                frame(
                    &ctx,
                    &mut app,
                    vec![Event::PointerMoved(pos2(600., 260. + n as f32))],
                );
                times.push(start.elapsed())
            }
            times.sort();
            println!(
                "table 120 frames CPU p50 {:?} p95 {:?}",
                times[60], times[114]
            );
            let large = app
                .book
                .pages
                .iter()
                .position(|p| p.title == "Big page")
                .unwrap();
            app.open(large);
            app.shots = None;
            app.dirty = None;
            let mut frames = vec![];
            for n in 0..61 {
                let start = Instant::now();
                frame(
                    &ctx,
                    &mut app,
                    vec![Event::PointerMoved(pos2(626., 230. + n as f32))],
                );
                frames.push(start.elapsed())
            }
            let cold = frames.remove(0);
            frames.sort();
            println!(
                "large page CPU cold {cold:?}, warm p50 {:?} p95 {:?}",
                frames[30], frames[57]
            );
        }
    }
    #[test]
    fn create_edit_switch_restore() {
        let ctx = Context::default();
        skin::fonts(&ctx);
        let path = std::env::temp_dir().join(format!("skalda-ui-{}.json", std::process::id()));
        let mut app = Client::new(
            Book::default(),
            path.clone(),
            std::fs::File::open(std::env::current_exe().unwrap()).unwrap(),
        );
        app.shots = None;
        frame(&ctx, &mut app, vec![]);
        frame(&ctx, &mut app, vec![]);
        click(&ctx, &mut app, 23., 210.);
        assert!(app.folded.contains(&1));
        assert_eq!(app.book.active, 0);
        click(&ctx, &mut app, 23., 210.);
        assert!(!app.folded.contains(&1));
        click(&ctx, &mut app, 194., 78.);
        assert_eq!(app.book.pages.len(), 6);
        frame(&ctx, &mut app, vec![Event::Text("Новая заметка".into())]);
        assert_eq!(app.book.pages[5].title, "Новая заметка");
        click(&ctx, &mut app, 609., 321.);
        frame(&ctx, &mut app, vec![Event::Text("Тест ввода".into())]);
        assert_eq!(app.book.pages[5].text, "Тест ввода");
        click(&ctx, &mut app, 1191., 35.);
        assert_eq!(app.book.pages[5].text, "");
        click(&ctx, &mut app, 1227., 35.);
        assert_eq!(app.book.pages[5].text, "Тест ввода");
        click(&ctx, &mut app, 313., 30.);
        assert_eq!(app.book.active, 0);
        click(&ctx, &mut app, 95., 316.);
        assert_eq!(app.book.active, 4);
        click(&ctx, &mut app, 422., 199.);
        assert_eq!(app.book.pages[4].tracker.as_ref().unwrap().view, 1);
        click(&ctx, &mut app, 501., 199.);
        assert_eq!(app.book.pages[4].tracker.as_ref().unwrap().view, 2);
        click(&ctx, &mut app, 1282., 199.);
        frame(&ctx, &mut app, vec![]);
        click(&ctx, &mut app, 605., 381.);
        frame(
            &ctx,
            &mut app,
            vec![Event::Text("Контрольная точка".into())],
        );
        click(&ctx, &mut app, 696., 432.);
        click(&ctx, &mut app, 812., 550.);
        assert!(
            app.book.pages[4]
                .tracker
                .as_ref()
                .unwrap()
                .markdown()
                .contains("Контрольная точка · В работе")
        );
        app.save();
        let book = Book::read(&path).unwrap();
        assert_eq!(book.pages[5].text, "Тест ввода");
        assert_eq!(book.pages[4].tracker.as_ref().unwrap().view, 2);
        std::fs::remove_file(path).unwrap();
    }
}
