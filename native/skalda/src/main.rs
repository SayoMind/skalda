#![windows_subsystem = "windows"]
mod backup;
mod blocks;
mod editor;
mod formula;
mod import;
mod ink;
mod journal;
mod lan;
mod locale;
use locale::tr;
mod media;
mod model;
mod relations;
mod runner;
mod search;
mod setup;
mod sharing;
mod skin;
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
fn egui_scroll(ui: &Ui, salt: (&str, usize)) -> f32 {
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
    texture: Option<(usize, bool, TextureHandle, Color32)>,
    blocks: blocks::Blocks,
    sharing: sharing::Sharing,
    installer: Option<setup::Setup>,
    runner: runner::Runner,
    shots: Option<PathBuf>,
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
            texture: None,
            blocks: Default::default(),
            sharing: Default::default(),
            installer: None,
            runner: Default::default(),
            shots: std::env::var_os("SKALDA_RUST_SHOTS").map(PathBuf::from),
            frame: 0,
            insert_menu: false,
            drafts: Default::default(),
            baseline: None,
            last_checkpoint: None,
        }
    }
    fn change(&mut self) {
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
    fn sidebar(&mut self, ui: &mut Ui, s: Skin, w: f32, h: f32) {
        let p = ui.painter().clone();
        let x = 12.;
        let width = w - 24.;
        if s.button(ui, r(w - 48., 14., 36., 36.), "", "Свернуть панель", false) {
            self.compact = !self.compact
        }
        if self.compact {
            for (i, (glyph, tip)) in [
                ("", "Поиск"),
                ("", "Создать страницу"),
                ("", "Настройки"),
            ]
            .iter()
            .enumerate()
            {
                if s.button(ui, r(x, 62. + i as f32 * 40., 36., 36.), glyph, tip, false) {
                    match i {
                        0 => {
                            self.compact = false;
                            self.find = true
                        }
                        1 => self.create(false),
                        _ => self.panel = Panel::Settings,
                    }
                }
            }
            return;
        }
        p.text(pos2(24., 32.), Align2::CENTER_CENTER, "", icon(16.), s.ink);
        s.text(
            &p,
            r(43., 14., w - 96., 36.),
            tr("Пространство"),
            bold(14.),
            s.ink,
        );
        p.rect_filled(r(x, 62., width - 44., 36.), 9, s.well);
        p.text(
            pos2(x + 17., 80.),
            Align2::CENTER_CENTER,
            "",
            icon(14.),
            s.ink,
        );
        let input = ui.place(
            r(x + 33., 66., width - 87., 28.),
            TextEdit::singleline(&mut self.query)
                .id_salt("find")
                .hint_text(crate::locale::tr("Поиск"))
                .font(FontId::proportional(14.))
                .frame(false)
                .vertical_align(Align::Center),
        );
        if self.query.is_empty() && !input.has_focus() {
            p.text(
                pos2(w - 68., 80.),
                Align2::RIGHT_CENTER,
                "Ctrl+P",
                FontId::proportional(12.),
                s.muted,
            );
        }
        if self.find {
            input.request_focus();
            self.find = false
        }
        let b = r(w - 48., 62., 36., 36.);
        s.raised(&p, b, s.plate);
        if s.button(ui, b, "", "Новая страница   Ctrl+N", false) {
            self.create(false)
        }
        p.rect_filled(r(x, 108., width, 36.), 10, s.well);
        let mut left = x + 3.;
        for (i, (name, size)) in [("Все", 51.), ("Избранное", 94.), ("Недавние", width - 155.)]
            .iter()
            .enumerate()
        {
            if s.button(ui, r(left, 111., *size, 30.), name, name, self.mode == i) {
                self.mode = i
            }
            left += size + 2.;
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
        let height = if tree.snippets.is_empty() { 32. } else { 52. };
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
            158.
        };
        ui.scope_builder(
            UiBuilder::new().max_rect(r(x, top, width, h - top - 64.)),
            |ui| {
                if listing.is_empty() {
                    ui.label(crate::locale::tr("Ничего не найдено"));
                }
                ui.spacing_mut().item_spacing.y = 4.;
                let salt = ("pages", self.mode);
                let mut scroll = ScrollArea::vertical().id_salt(salt).auto_shrink(false);
                if self.reveal {
                    self.reveal = false;
                    if let Some(row) = listing.iter().position(|&(i, _, _)| i == self.book.active) {
                        let y = row as f32 * (height + 4.);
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
                        let active = i == self.book.active;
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
                                    painter.rect_filled(b, 8, s.active);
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
                        if active || resp.hovered() {
                            s.raised(painter, b, if active { s.active } else { s.plate });
                        }
                        let page = &self.book.pages[i];
                        let dx = b.left() + 28. + (d.min(5) * 12) as f32;
                        if branch {
                            let arrow = r(dx - 28., b.top(), 20., 32.);
                            let expanded = !self.folded.contains(&i);
                            painter.text(
                                arrow.center(),
                                Align2::CENTER_CENTER,
                                if expanded { "" } else { "" },
                                icon(10.),
                                s.muted,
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
                        painter.text(
                            pos2(dx, b.center().y),
                            Align2::CENTER_CENTER,
                            if page.favorite {
                                ""
                            } else if page.tracker.is_some() {
                                "\u{e8fd}"
                            } else if page.cover > 0 {
                                ""
                            } else {
                                "\u{e8a5}"
                            },
                            icon(14.),
                            if active { s.accent } else { s.muted },
                        );
                        s.text(
                            painter,
                            r(dx + 16., b.top(), b.right() - dx - 24., 32.),
                            page.name(),
                            if active {
                                bold(13.5)
                            } else {
                                FontId::proportional(14.)
                            },
                            s.ink,
                        );
                        if let Some(snippet) = tree.snippets.get(&i) {
                            s.text(
                                painter,
                                r(dx + 16., b.top() + 26., b.right() - dx - 24., 21.),
                                snippet,
                                FontId::proportional(12.),
                                s.muted,
                            );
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
        s.raised(&p, r(x, h - 48., width, 36.), s.plate);
        for (i, (glyph, tip)) in [
            ("", "Открыть папку заметок"),
            ("", "Корзина"),
            (if s.dark { "" } else { "" }, "Сменить тему"),
            ("", "Настройки"),
            ("", "Совместная работа"),
        ]
        .iter()
        .enumerate()
        {
            let left = if i == 0 {
                x
            } else {
                w - 48. - (if i == 4 { 3 } else { 3 - i }) as f32 * 40.
            };
            if s.button(
                ui,
                r(left, h - 48., 36., 36.),
                glyph,
                tip,
                (i == 1 && self.mode == 3)
                    || (i == 4 && (self.sharing.visible || self.sharing.active())),
            ) {
                match i {
                    0 => {
                        let _ = std::process::Command::new("explorer.exe")
                            .arg(self.path.parent().unwrap())
                            .spawn();
                    }
                    1 => {
                        self.query.clear();
                        self.mode = if self.mode == 3 { 0 } else { 3 }
                    }
                    2 => {
                        self.book.dark = !s.dark;
                        self.change()
                    }
                    4 => {
                        self.sharing.visible ^= true;
                        self.panel = Panel::None
                    }
                    _ => self.panel = Panel::Settings,
                }
            }
        }
    }
    fn tabs(&mut self, ui: &mut Ui, s: Skin, w: f32, right: f32, top: Color32) {
        let p = ui.painter().clone();
        let room = right - w - 190.;
        let overflow = self.book.tabs.len() as f32 * 126. > room;
        let available = room - if overflow { 80. } else { 0. };
        let slots = ((available / 126.).floor() as usize).max(1);
        let n = self.book.tabs.len();
        let selected = self
            .book
            .tabs
            .iter()
            .position(|&i| i == self.book.active)
            .unwrap_or_default();
        self.first = self
            .first
            .min(n.saturating_sub(slots))
            .clamp((selected + 1).saturating_sub(slots), selected);
        let size = (available / n.min(slots) as f32).min(205.).floor();
        for (j, id) in self
            .book
            .tabs
            .clone()
            .into_iter()
            .skip(self.first)
            .take(slots)
            .enumerate()
        {
            let active = id == self.book.active;
            let y = if active { 10. } else { 16. };
            let b = r(w + j as f32 * size, y, size - 2., 64. - y);
            let rad = CornerRadius {
                nw: 11,
                ne: 11,
                sw: 0,
                se: 0,
            };
            s.shade(&p, b, 10, 8);
            p.rect_filled(b, rad, if active { top } else { s.plate });
            let color = if active
                && (self.book.pages[id].cover > 0 || self.book.pages[id].photo.is_some())
            {
                Color32::WHITE
            } else {
                s.ink
            };
            s.text(
                &p,
                r(b.left() + 13., y, b.width() - 44., b.height()),
                self.book.pages[id].name(),
                if active {
                    bold(13.)
                } else {
                    FontId::proportional(13.)
                },
                color,
            );
            let resp = ui
                .allocate_rect(r(b.left(), y, b.width() - 29., b.height()), Sense::click())
                .on_hover_text(self.book.pages[id].name());
            if resp.clicked() {
                self.open(id)
            }
            let close = r(b.right() - 29., b.center().y - 14., 28., 28.);
            let response = ui
                .allocate_rect(close, Sense::click())
                .on_hover_text("Закрыть вкладку");
            if n > 1 && (active || response.hovered()) {
                p.text(close.center(), Align2::CENTER_CENTER, "", icon(10.), color);
            }
            if response.clicked() || resp.middle_clicked() {
                self.close(id, false)
            }
        }
        let x = w + size * slots.min(n) as f32 + 6.;
        s.raised(
            &p,
            r(x, 14., if slots < n { 114. } else { 36. }, 36.),
            s.plate,
        );
        if s.button(ui, r(x, 14., 36., 36.), "", "Новая страница", false) {
            self.create(false)
        }
        if slots < n {
            for (k, g) in ["", ""].iter().enumerate() {
                if s.button(
                    ui,
                    r(x + 40. + k as f32 * 36., 14., 34., 36.),
                    g,
                    "Перейти к вкладке",
                    false,
                ) {
                    let next = if k == 0 {
                        selected.saturating_sub(1)
                    } else {
                        (selected + 1).min(n - 1)
                    };
                    self.open(self.book.tabs[next]);
                }
            }
        }
    }
    fn document(&mut self, ui: &mut Ui, s: Skin, b: Rect) {
        let id = self.book.active;
        let p = ui.painter().clone();
        let photo = self.media.cover(ui.ctx(), &self.book.pages[id], &self.path);
        let cover = self.book.pages[id].cover;
        if cover != 0
            && self
                .texture
                .as_ref()
                .is_none_or(|t| t.0 != cover || t.1 != s.dark)
        {
            let (tex, top) = landscape(ui.ctx(), cover, s.dark);
            self.texture = Some((cover, s.dark, tex, top));
        }
        let top = if photo.is_some() {
            if s.dark { col(0x263336) } else { col(0x415558) }
        } else if cover == 0 {
            s.plate
        } else {
            self.texture.as_ref().unwrap().3
        };
        let head = b.shrink2(vec2(2.67, 0.));
        let active_before = self.book.active;
        self.tabs(ui, s, head.left(), head.right(), top);
        if active_before != self.book.active {
            ui.ctx().request_repaint();
        }

        let height = if cover == 0 && photo.is_none() {
            62.
        } else {
            (b.height() * 0.26).clamp(128., 240.)
        };
        let banner = r(head.left(), head.top(), head.width(), height + 22.);
        s.shade(&p, banner, 10, 12);
        p.rect_filled(
            banner,
            CornerRadius {
                nw: if self.book.tabs.get(self.first) == Some(&id) {
                    0
                } else {
                    10
                },
                ne: 10,
                sw: 0,
                se: 0,
            },
            top,
        );
        if let Some(tex) = photo {
            media::banner(&p, banner, &tex, top, s.dark)
        } else if cover > 0 {
            let tex = &self.texture.as_ref().unwrap().2;
            p.add(
                epaint::RectShape::filled(
                    banner.shrink2(vec2(0., 3.)).translate(vec2(0., 3.)),
                    5,
                    Color32::WHITE,
                )
                .with_texture(tex.id(), r(0., 0., 1., 1.)),
            );
        }
        let group = r(b.right() - 302., banner.top() + 12., 284., 36.);
        s.raised(&p, group, s.plate);
        for (i, (g, t)) in [
            (
                if self.book.pages[id].tracker.is_some() {
                    ""
                } else if self.edit {
                    ""
                } else {
                    ""
                },
                if self.book.pages[id].tracker.is_some() {
                    "Новая задача"
                } else {
                    "Редактировать / просмотреть   Ctrl+E"
                },
            ),
            (
                if self.book.pages[id].favorite {
                    ""
                } else {
                    ""
                },
                "Избранное",
            ),
            ("", "Оформление страницы"),
            ("\u{e90a}", "Комментарии"),
            ("\u{e81c}", "История версий"),
            ("\u{e71b}", "Ссылки"),
            ("\u{e712}", "Действия со страницей"),
        ]
        .iter()
        .enumerate()
        {
            if s.button(
                ui,
                r(group.left() + 4. + i as f32 * 40., group.top(), 36., 36.),
                g,
                t,
                i == 1 && self.book.pages[id].favorite,
            ) {
                match i {
                    0 if self.book.pages[id].tracker.is_some() => {
                        self.book.pages[id]
                            .tracker
                            .as_mut()
                            .unwrap()
                            .add(chrono::Local::now().date_naive());
                    }
                    0 => self.edit = !self.edit,
                    1 => {
                        self.book.pages[id].favorite ^= true;
                        self.change()
                    }
                    2 => self.panel = Panel::Appearance,
                    3 => {
                        if self.edit {
                            self.drafts.entry(id).or_default().quote =
                                editor::selected(ui.ctx(), id, &self.book.pages[id].text);
                        }
                        self.panel = Panel::Comments
                    }
                    4 => self.panel = Panel::History,
                    5 => self.panel = Panel::Links,
                    _ => self.panel = Panel::Actions,
                }
            }
        }
        let sheet = Rect::from_min_max(pos2(b.left(), b.top() + height), b.max);
        s.shade(&p, sheet, 12, 16);
        p.rect_filled(sheet, 12, s.paper);
        let width =
            (b.width() - 74.).min(if self.book.pages[id].tracker.is_some() || self.book.wide {
                1400.
            } else {
                745.
            });
        let area = r(
            sheet.center().x - width / 2.,
            sheet.top() + 20.,
            width,
            sheet.height() - 36.,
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
            let mut document = ScrollArea::vertical()
                .auto_shrink(false)
                .id_salt(("document", id, self.edit));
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
                ui.set_width(width - 12.);
                ui.add_space(13.);
                let (left, tail) = self.book.pages.split_at_mut(id);
                let (page, right) = tail.split_first_mut().unwrap();
                let catalog = relations::Catalog(left, right);
                let title = ui.add(
                    TextEdit::singleline(&mut page.title)
                        .id_salt(("title", id))
                        .frame(false)
                        .font(bold(36.))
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
                ui.add_space(16.);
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
        if self.panel == Panel::None {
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
            Window::new(tr(name))
                .id(Id::new(("drawer", name, id)))
                .open(&mut visible)
                .anchor(Align2::RIGHT_TOP, [-20., 122.])
                .resizable(false)
                .collapsible(false)
                .fade_in(false)
                .frame(
                    Frame::window(&ctx.style())
                        .fill(s.paper)
                        .inner_margin(16)
                        .corner_radius(12)
                        .stroke(Stroke::NONE),
                )
                .show(ctx, |ui| {
                    ui.set_width(326.);
                    ScrollArea::vertical()
                        .max_height(ctx.content_rect().height() - 224.)
                        .show(ui, |ui| {
                            ui.set_width(313.);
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
            if !visible {
                self.panel = Panel::None
            }
            return;
        }
        if self.panel == Panel::Export {
            Window::new(crate::locale::tr("Экспорт"))
                .open(&mut visible)
                .anchor(Align2::RIGHT_TOP, [-20., 122.])
                .fade_in(false)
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
            .open(&mut visible)
            .fade_in(false)
            .fade_out(false)
            .id(Id::new("tools"))
            .collapsible(false)
            .resizable(false)
            .anchor(Align2::RIGHT_TOP, [-22., 123.])
            .frame(
                Frame::window(&ctx.style())
                    .fill(s.paper)
                    .inner_margin(16)
                    .corner_radius(12)
                    .stroke(Stroke::NONE),
            );
        let mut content = |ui: &mut Ui| {
            ui.set_width(300.);
            ui.add_space(2.);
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
            if self.panel == Panel::Settings {
                ui.label(RichText::new(crate::locale::tr("Интерфейс")).font(bold(15.)));
                ui.add_space(6.);
            } else {
                let labels = if appearance {
                    vec![
                        "Без обложки",
                        "Горные хребты",
                        "Северное сияние",
                        "Песчаные дюны",
                    ]
                } else {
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
                    if !appearance {
                        s.raised(ui.painter(), b, s.plate);
                    }
                    if s.button(
                        ui,
                        b,
                        label,
                        label,
                        appearance
                            && self.book.pages[id].photo.is_none()
                            && self.book.pages[id].cover == i,
                    ) {
                        if appearance {
                            let page = &mut self.book.pages[id];
                            page.checkpoint(journal::Revision::from(page));
                            page.photo = None;
                            page.cover = i;
                            self.change()
                        } else if i == 3 {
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
                    ui.add_space(4.);
                }
                if appearance {
                    ui.label(crate::locale::tr(
                        "Перетащите сюда изображение для своей обложки.",
                    ));
                }
                return;
            }
            ui.horizontal(|ui| {
                relations::controls(ui, s);
                let old = self.book.language;
                ComboBox::from_id_salt("language")
                    .width(300.)
                    .selected_text(format!(
                        "{}    ·    {}",
                        tr("Язык интерфейса"),
                        locale::visual(locale::NAMES[old])
                    ))
                    .show_ui(ui, |ui| {
                        for (i, name) in locale::NAMES.iter().enumerate() {
                            ui.selectable_value(&mut self.book.language, i, locale::visual(name));
                        }
                    });
                if old != self.book.language {
                    self.change();
                    ctx.request_repaint();
                }
            });
            ui.add_space(6.);
            if s.check(ui, &mut self.book.wide, tr("Во всю ширину"), false)
                .changed()
            {
                self.change()
            }
            if s.check(ui, &mut self.book.dark, tr("Тёмная тема"), false)
                .changed()
            {
                self.change()
            }
            ui.add_space(12.);
            ui.label(crate::locale::tr("Акцентный цвет"));
            ui.horizontal(|ui| {
                for (i, name) in ["Мох", "Озеро", "Клюква", "Охра"].iter().enumerate()
                {
                    let (b, resp) = ui.allocate_exact_size(vec2(38., 38.), Sense::click());
                    ui.painter()
                        .circle_filled(b.center(), 14., Skin::new(s.dark, i).accent);
                    if self.book.accent == i {
                        ui.painter().text(
                            b.center(),
                            Align2::CENTER_CENTER,
                            "",
                            icon(14.),
                            s.paper,
                        );
                    }
                    if resp.on_hover_text(*name).clicked() {
                        self.book.accent = i;
                        self.change()
                    }
                }
            });
            ui.add_space(16.);
            ui.label(RichText::new(crate::locale::tr("Хранилище")).font(bold(15.)));
            ui.add_space(4.);
            if journal::action(ui, s, "Создать резервную копию", false) {
                self.status = match backup::write(&self.book, &self.path) {
                    Ok(p) => format!("Сохранено в {p}"),
                    Err(e) => e.to_string(),
                }
            }
            ui.add_space(5.);
            if journal::action(ui, s, "Открыть папку копий", false) {
                let dir = self.path.parent().unwrap().join("Backups");
                let _ = std::fs::create_dir_all(&dir);
                let _ = std::process::Command::new("explorer.exe").arg(dir).spawn();
            }
            ui.add_space(10.);
            ui.label(RichText::new(crate::locale::tr("Перетащите архив копии в окно, чтобы открыть его отдельно. Для импорта перетащите базу Skalda, таблицу или текстовый файл.")).size(13.).color(s.muted));
        };
        tools.show(ctx, &mut content);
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
        ];
        let index = self.frame / 12;
        if index >= names.len() * 2 {
            ctx.send_viewport_cmd(ViewportCommand::Close);
            return;
        }
        if self.frame % 12 == 0 {
            self.tree = None;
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
            w.corner_radius = CornerRadius::same(8);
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
        v.extreme_bg_color = tint(s.paper, s.well, 0.55);
        v.window_stroke = Stroke::NONE;
        v.window_corner_radius = CornerRadius::same(12);
        v.window_fill = s.paper;
        ctx.set_visuals(v);
        CentralPanel::default()
            .frame(Frame::NONE.fill(s.base))
            .show(ctx, |ui| {
                let b = ui.max_rect();
                let (w, h) = (b.width(), b.height());
                let side = if self.compact { 60. } else { 266. };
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
                let bar = r(w - 132., 14., 120., 36.);
                s.raised(&p, bar, s.plate);
                for (i, (g, tip)) in [("", "Свернуть"), ("", "Развернуть"), ("", "Закрыть")]
                    .iter()
                    .enumerate()
                {
                    if s.button(
                        ui,
                        r(bar.left() + 2. + i as f32 * 40., 14., 36., 36.),
                        g,
                        tip,
                        false,
                    ) {
                        ctx.send_viewport_cmd(match i {
                            0 => ViewportCommand::Minimized(true),
                            1 => maximize.clone(),
                            _ => ViewportCommand::Close,
                        });
                    }
                }
                self.sidebar(ui, s, side, h);
                self.document(ui, s, r(side, 64., w - side - 10., h - 74.));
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
                .fade_in(false)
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
    fn update(&mut self, ctx: &Context, _: &mut eframe::Frame) {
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
        click(&ctx, &mut app, 235., 80.);
        assert_eq!(app.book.pages.len(), 6);
        frame(&ctx, &mut app, vec![Event::Text("Новая заметка".into())]);
        assert_eq!(app.book.pages[5].title, "Новая заметка");
        click(&ctx, &mut app, 609., 321.);
        frame(&ctx, &mut app, vec![Event::Text("Тест ввода".into())]);
        assert_eq!(app.book.pages[5].text, "Тест ввода");
        click(&ctx, &mut app, 313., 30.);
        assert_eq!(app.book.active, 0);
        click(&ctx, &mut app, 95., 316.);
        assert_eq!(app.book.active, 4);
        click(&ctx, &mut app, 451., 247.);
        assert_eq!(app.book.pages[4].tracker.as_ref().unwrap().view, 1);
        click(&ctx, &mut app, 551., 247.);
        assert_eq!(app.book.pages[4].tracker.as_ref().unwrap().view, 2);
        click(&ctx, &mut app, 1268., 247.);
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
