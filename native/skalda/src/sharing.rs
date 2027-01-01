//! Explicit, one-document collaboration over a trusted filesystem.
use crate::{
    journal::action,
    model::{Book, Page},
    skin::*,
};
use eframe::egui::*;
use std::{
    collections::HashMap,
    fs,
    io::{self, Read, Write},
    path::{Path, PathBuf},
    sync::mpsc,
    thread,
    time::{Duration, Instant},
};
use yrs::{Doc, GetString, ReadTxn, StateVector, Text, Transact, Update, updates::decoder::Decode};
pub(crate) const MAX: usize = 8 * 1024 * 1024;
#[derive(Default)]
struct Replica {
    doc: Doc,
    text: String,
}
impl Replica {
    fn local(&mut self, new: &str) {
        if new == self.text {
            return;
        }
        let old = self.text.as_str();
        let mut prefix = 0;
        for (a, b) in old.chars().zip(new.chars()) {
            if a != b {
                break;
            }
            prefix += a.len_utf8()
        }
        let mut suffix = 0;
        for (a, b) in old[prefix..].chars().rev().zip(new[prefix..].chars().rev()) {
            if a != b {
                break;
            }
            suffix += a.len_utf8()
        }
        let body = self.doc.get_or_insert_text("text");
        let mut tx = self.doc.transact_mut();
        let len = old.len() - prefix - suffix;
        if len > 0 {
            body.remove_range(&mut tx, prefix as u32, len as u32)
        }
        if new.len() > prefix + suffix {
            body.insert(&mut tx, prefix as u32, &new[prefix..new.len() - suffix])
        }
        self.text = new.to_owned();
    }
    fn encode(&self) -> Vec<u8> {
        self.doc
            .transact()
            .encode_state_as_update_v1(&StateVector::default())
    }
    fn merge(&mut self, data: &[u8]) -> io::Result<()> {
        if data.len() > MAX {
            return Err(io::Error::other("Слишком большой файл совместной работы"));
        }
        let patch = Update::decode_v1(data)
            .map_err(|_| io::Error::other("Не удалось прочитать изменения"))?;
        let body = self.doc.get_or_insert_text("text");
        let mut tx = self.doc.transact_mut();
        tx.apply_update(patch)
            .map_err(|_| io::Error::other("Конфликт данных"))?;
        self.text = body.get_string(&tx);
        Ok(())
    }
}
pub(crate) enum Event {
    Ready,
    Remote(Vec<u8>),
    Saved,
    Error(String),
}
pub(crate) struct Exchange {
    pub(crate) tx: mpsc::Sender<Vec<u8>>,
    pub(crate) rx: mpsc::Receiver<Event>,
    pub(crate) worker: Option<thread::JoinHandle<()>>,
}
struct Session {
    replica: Replica,
    page: usize,
    location: PathBuf,
    ready: bool,
    pending: usize,
    wire: Exchange,
    checkpoint: bool,
}
#[derive(Default)]
pub struct Sharing {
    pub visible: bool,
    confirm: bool,
    example: bool,
    last_remote: Option<Instant>,
    pub folder: String,
    pub mode: usize,
    ip: String,
    token: String,
    invite: String,
    state: Option<Session>,
    message: String,
}
fn publish(path: &Path, bytes: &[u8]) -> io::Result<()> {
    if bytes.len() > MAX {
        return Err(io::Error::other("История превысила лимит 8 МиБ"));
    }
    let tmp = path.with_extension("tmp");
    let mut out = fs::File::create_new(&tmp)?;
    out.write_all(bytes)?;
    out.sync_all()?;
    drop(out);
    fs::rename(tmp, path)
}
fn connect(dir: PathBuf, initial: Option<Vec<u8>>) -> Exchange {
    let (send, rx) = mpsc::channel();
    let (tx, recv) = mpsc::channel::<Vec<u8>>();
    let worker = thread::spawn(move || {
        let work = || -> io::Result<()> {
            let path = dir.join(format!("{}.yrs", crate::relations::uid()));
            let manifest = dir.join("skalda-share.txt");
            if let Some(data) = initial {
                fs::create_dir(&dir)?;
                publish(&path, &data)?;
                fs::write(&manifest, "SkaldaText/1")?;
            } else if fs::metadata(&manifest)?.len() != 12
                || fs::read(&manifest)? != b"SkaldaText/1"
            {
                return Err(io::Error::other("Выберите папку с файлом skalda-share.txt"));
            }
            let mut known = HashMap::new();
            let mut first = true;
            loop {
                let mut total = 0;
                for entry in fs::read_dir(&dir)? {
                    let entry = entry?;
                    let file = entry.path();
                    if !entry.file_type()?.is_file()
                        || file == path
                        || file.extension().is_none_or(|s| s != "yrs")
                    {
                        continue;
                    }
                    let info = entry.metadata()?;
                    let tag = (info.len(), info.modified()?);
                    total += info.len();
                    if total > 64 * 1024 * 1024 || known.len() > 256 {
                        return Err(io::Error::other("Превышен размер общей папки"));
                    }
                    if known.get(&file) == Some(&tag) {
                        continue;
                    }
                    let mut buf = vec![];
                    fs::File::open(&file)?
                        .take(MAX as u64 + 1)
                        .read_to_end(&mut buf)?;
                    if send.send(Event::Remote(buf)).is_err() {
                        return Ok(());
                    }
                    known.insert(file, tag);
                }
                if first {
                    first = false;
                    if send.send(Event::Ready).is_err() {
                        return Ok(());
                    }
                }
                match recv.recv_timeout(Duration::from_millis(650)) {
                    Ok(mut buf) => {
                        let mut n = 1;
                        while let Ok(next) = recv.try_recv() {
                            buf = next;
                            n += 1
                        }
                        publish(&path, &buf)?;
                        for _ in 0..n {
                            let _ = send.send(Event::Saved);
                        }
                    }
                    Err(mpsc::RecvTimeoutError::Disconnected) => break,
                    Err(_) => {}
                }
            }
            Ok(())
        };
        if let Err(e) = work() {
            let _ = send.send(Event::Error(e.to_string()));
        }
    });
    Exchange {
        tx,
        rx,
        worker: Some(worker),
    }
}
impl Sharing {
    pub fn active(&self) -> bool {
        self.state.is_some()
    }
    fn network(
        &mut self,
        book: &Book,
        host: bool,
    ) -> std::result::Result<(), Box<dyn std::error::Error>> {
        let mut replica = Replica::default();
        self.invite.clear();
        let wire = if host {
            let p = &book.pages[book.active];
            if p.tracker.is_some() || p.text.len() > MAX / 2 {
                return Err("Выберите текстовую страницу до 4 МиБ".into());
            }
            replica.local(&p.text);
            let (wire, invite) = crate::lan::host(&self.ip, replica.encode())?;
            self.invite = invite;
            wire
        } else {
            let wire = crate::lan::join(&self.token)?;
            self.token.clear();
            wire
        };
        self.last_remote = None;
        self.state = Some(Session {
            replica,
            page: if host { book.active } else { usize::MAX },
            wire,
            ready: false,
            location: PathBuf::new(),
            pending: 0,
            checkpoint: false,
        });
        Ok(())
    }
    fn begin(&mut self, book: &Book, create: bool) -> io::Result<()> {
        let mut dir = PathBuf::from(self.folder.trim().trim_matches('"'));
        if !dir.is_absolute() {
            return Err(io::Error::other("Укажите полный путь к общей папке"));
        }
        let mut replica = Replica::default();
        let initial = if create {
            let p = &book.pages[book.active];
            if p.tracker.is_some() {
                return Err(io::Error::other("Откройте текстовую страницу"));
            }
            if p.text.len() > MAX / 2 {
                return Err(io::Error::other("Текст больше 4 МиБ"));
            }
            replica.local(&p.text);
            dir.push(format!("Skalda-{}", crate::relations::uid()));
            Some(replica.encode())
        } else {
            None
        };
        self.last_remote = None;
        self.state = Some(Session {
            replica,
            page: if create { book.active } else { usize::MAX },
            wire: connect(dir.clone(), initial),
            ready: false,
            location: dir,
            pending: 0,
            checkpoint: false,
        });
        Ok(())
    }
    pub fn tick(&mut self, book: &mut Book, ctx: &Context) -> bool {
        let Some(state) = &mut self.state else {
            return false;
        };
        ctx.request_repaint_after(Duration::from_millis(250));
        let mut changed = false;
        if let Some(p) = book.pages.get(state.page) {
            if p.deleted {
                self.message = "Страница удалена, обмен остановлен".into();
                self.state = None;
                return false;
            }
            if state.replica.text != p.text {
                state.replica.local(&p.text);
                if state.wire.tx.send(state.replica.encode()).is_ok() {
                    state.pending += 1
                }
            }
        }
        while let Ok(event) = state.wire.rx.try_recv() {
            match event {
                Event::Remote(bytes) => {
                    if let Err(e) = state.replica.merge(&bytes) {
                        self.message = e.to_string();
                        self.visible = true;
                        self.state = None;
                        return changed;
                    }
                    if let Some(p) = book.pages.get_mut(state.page)
                        && p.text != state.replica.text
                    {
                        if !state.checkpoint {
                            p.checkpoint(crate::journal::Revision::from(p));
                            state.checkpoint = true
                        }
                        self.last_remote = Some(Instant::now());
                        p.text = state.replica.text.clone();
                        changed = true
                    }
                }
                Event::Ready => {
                    state.ready = true;
                    if state.page == usize::MAX {
                        state.page = book.pages.len();
                        book.pages.push(Page {
                            title: "Общая заметка".into(),
                            text: state.replica.text.clone(),
                            ..Page::default()
                        });
                        book.open(state.page);
                        changed = true
                    }
                }
                Event::Saved => state.pending = state.pending.saturating_sub(1),
                Event::Error(e) => {
                    self.message = e;
                    self.visible = true;
                    self.state = None;
                    return changed;
                }
            }
        }
        changed
    }
    pub fn finish(&mut self) {
        if let Some(state) = self.state.take() {
            drop(state.wire.tx);
            drop(state.wire.rx);
            if let Some(worker) = state.wire.worker {
                let start = Instant::now();
                while !worker.is_finished() && start.elapsed() < Duration::from_secs(2) {
                    thread::sleep(Duration::from_millis(10));
                }
            }
        }
    }

    pub fn dismiss(&mut self) -> bool {
        let was = self.confirm || self.visible;
        self.confirm = false;
        self.visible = false;
        was
    }
    pub fn preview(&mut self) {
        self.example = true;
        self.confirm = true;
        self.mode = 1;
    }
    pub fn banner(&mut self, ui: &mut Ui, s: Skin, id: usize) -> bool {
        if !self.example
            && !self
                .state
                .as_ref()
                .is_some_and(|session| session.page == id)
        {
            return false;
        }
        let mut clicked = false;
        Frame::NONE
            .fill(s.plate)
            .inner_margin(Margin::symmetric(14, 10))
            .corner_radius(R_SHEET)
            .shadow(epaint::Shadow {
                offset: [0, 5],
                blur: 18,
                spread: 0,
                color: alpha(0x16100a, if s.dark { 0.56 } else { 0.16 }),
            })
            .show(ui, |ui| {
                ui.set_min_width(ui.available_width());
                ui.horizontal_wrapped(|ui| {
                    crate::panels::chip(
                        ui,
                        if self.mode == 1 {
                            "LAN P2P"
                        } else {
                            "Общая папка"
                        },
                        if s.dark { col(0x71c28b) } else { col(0x2e7747) },
                    );
                    ui.label(if self.example {
                        "Общая страница · Алексей · Ноутбук"
                    } else if self
                        .state
                        .as_ref()
                        .is_some_and(|v| v.ready && v.pending == 0)
                    {
                        "Обмен включён"
                    } else {
                        "Синхронизация…"
                    });
                    if self
                        .last_remote
                        .is_some_and(|t| t.elapsed() < Duration::from_secs(3))
                    {
                        crate::panels::chip(ui, "Получены правки", s.accent);
                    }
                });
                ui.add_space(8.);
                let at = ui.next_widget_position();
                for (i, (x, w, label)) in [
                    (0., 134., "Сохранить копию"),
                    (142., 112., "Отключиться"),
                    (262., 110., "Управление"),
                ]
                .into_iter()
                .enumerate()
                {
                    let b = r(at.x + x, at.y, w, 32.);
                    let enabled = i != 1
                        || self
                            .state
                            .as_ref()
                            .is_none_or(|v| v.pending == 0 || !v.ready);
                    ui.add_enabled_ui(enabled, |ui| {
                        s.plate_surface(ui.painter(), b, false);
                        let tone = if i == 1 {
                            Skin { ink: s.accent, ..s }
                        } else {
                            s
                        };
                        if tone.button(ui, b, label, label, false) {
                            match i {
                                0 => clicked = true,
                                1 => {
                                    self.state = None;
                                    self.last_remote = None;
                                }
                                _ => self.visible = true,
                            }
                        }
                    });
                }
            });
        ui.add_space(12.);
        clicked
    }
    pub fn show(&mut self, ctx: &Context, s: Skin, book: &Book) {
        if self.confirm {
            Window::new("Входящее приглашение").title_bar(false).anchor(Align2::RIGHT_BOTTOM,[-18.,-18.]).collapsible(false).resizable(false).fade_in(duration(0.18)>0.).frame(Frame::window(&ctx.style()).fill(if s.dark {s.paper}else{col(0xfcfaf7)}).inner_margin(15).corner_radius(R_SHEET).stroke(Stroke::NONE)).show(ctx,|ui|{
 ui.set_width(290.);if crate::panels::heading(ui,s,crate::Icon::Wifi,"Входящее приглашение"){self.confirm=false;self.token.clear();return}
 if self.example{
let mut text=text::LayoutJob::default();text.append("Мария · Планшет",0.,TextFormat::simple(medium(13.),s.ink));text.append(" делится страницей «План релиза v1.0» по локальной сети. Открыть в новой заметке?",0.,TextFormat::simple(FontId::proportional(13.),s.muted));
ui.label(text);
}else{ui.label("Открыть текст в новой заметке и включить совместное редактирование? Принимайте приглашения только от знакомых участников.");}
 ui.add_space(10.);
 let pos=ui.next_widget_position();
 let cancel=r(pos.x+113.,pos.y,90.,34.);
 s.plate_surface(ui.painter(),cancel,false);
 if s.button(ui,cancel,"Отклонить","Отклонить",false){self.token.clear();self.confirm=false}
 if crate::panels::primary(ui,s,r(pos.x+211.,pos.y,79.,34.),"Принять"){self.confirm=false;if !self.example&&let Err(e)=self.network(book,false){self.message=e.to_string();self.visible=true}}
 });
            return;
        }
        if !self.visible {
            return;
        }
        let mut open = true;
        let sheet = Window::new("Совместная работа")
            .open(&mut open)
            .anchor(Align2::RIGHT_TOP, [-20., 122.])
            .fade_in(crate::skin::duration(0.18) > 0.)
            .collapsible(false)
            .resizable(false)
            .frame(
                Frame::window(&ctx.style())
                    .fill(s.paper)
                    .inner_margin(16)
                    .corner_radius(12)
                    .stroke(Stroke::NONE),
            );
        let mut content = |ui: &mut Ui| {
            ui.set_width(358.);
            if let Some(session) = &self.state {
                ui.label(
                    RichText::new(if !session.ready {
                        "Подключение…"
                    } else if session.pending > 0 {
                        "Сохранение…"
                    } else {
                        "Обмен включён"
                    })
                    .font(bold(17.))
                    .color(s.accent),
                );
                if let Some(page) = book.pages.get(session.page) {
                    ui.label(page.name());
                }
                ui.add_space(8.);
                if self.mode == 1 {
                    if !session.ready && !self.invite.is_empty() {
                        ui.label("Приглашение действует 5 минут для одного подключения. Отправьте его только нужному человеку.");
                        if action(ui, s, "Скопировать приглашение", false) {
                            ctx.copy_text(self.invite.clone())
                        }
                    } else {
                        ui.label("Прямое соединение R3. При отключении заметки остаются у обоих участников.");
                    }
                } else {
                    let path = session.location.to_string_lossy();
                    ui.add(Label::new(path.as_ref()).wrap());
                    if action(ui, s, "Скопировать путь для коллег", false) {
                        ctx.copy_text(path.into_owned())
                    }
                    ui.label("После отключения общая папка и локальная копия останутся на месте.");
                }
                ui.add_space(8.);
                if (session.pending == 0 || !session.ready) && action(ui, s, "Отключиться", true)
                {
                    self.state = None
                }
            } else {
                crate::journal::segments(
                    ui,
                    s,
                    &["Общая папка", "В локальной сети"],
                    &mut self.mode,
                );
                ui.add_space(9.);
                if self.mode == 1 {
                    ui.label(RichText::new("Пригласить коллегу").font(bold(16.)));
                    ui.label("Оба участника смогут менять текст этой страницы. Вложения и комментарии останутся локально.");
                    Frame::NONE
                        .fill(s.well)
                        .corner_radius(crate::skin::R_CONTROL)
                        .inner_margin(9)
                        .show(ui, |ui| {
                            ui.add(
                                TextEdit::singleline(&mut self.ip)
                                    .desired_width(340.)
                                    .frame(false)
                                    .hint_text("Локальный IPv4 этого компьютера"),
                            );
                        });
                    if action(ui, s, "Создать приглашение", true) {
                        self.message.clear();
                        if let Err(e) = self.network(book, true) {
                            self.message = e.to_string()
                        }
                    }
                    ui.add_space(12.);
                    ui.label(RichText::new("Присоединиться").font(bold(16.)));
                    Frame::NONE
                        .fill(s.well)
                        .corner_radius(crate::skin::R_CONTROL)
                        .inner_margin(9)
                        .show(ui, |ui| {
                            ui.add(
                                TextEdit::singleline(&mut self.token)
                                    .password(true)
                                    .desired_width(340.)
                                    .frame(false)
                                    .hint_text("Приглашение Skalda Rust R3"),
                            );
                        });
                    if action(ui, s, "Открыть в новой заметке", false) {
                        self.message.clear();
                        self.confirm = true;
                        self.visible = false;
                    }
                } else {
                    ui.label(RichText::new("Общая папка Windows или SMB").font(bold(16.)));
                    ui.label("Создайте папку для текста текущей страницы или укажите путь, полученный от коллеги.");
                    ui.add_space(8.);
                    Frame::NONE
                        .fill(s.well)
                        .corner_radius(crate::skin::R_CONTROL)
                        .inner_margin(9)
                        .show(ui, |ui| {
                            ui.add(
                                TextEdit::singleline(&mut self.folder)
                                    .desired_width(340.)
                                    .frame(false)
                                    .hint_text(r"\\server\team"),
                            );
                        });
                    ui.add_space(8.);
                    ui.label("Люди с доступом к папке смогут читать текст и историю. Для изменений нужны права записи. Используйте доверенную папку. Вложения и комментарии остаются локально.");
                    ui.add_space(12.);
                    for (label, create) in [
                        ("Создать и передать текст страницы", true),
                        ("Подключиться в новой заметке", false),
                    ] {
                        if action(ui, s, label, create) {
                            self.message.clear();
                            if let Err(e) = self.begin(book, create) {
                                self.message = e.to_string()
                            }
                        }
                    }
                }
                if !self.message.is_empty() {
                    ui.label(&self.message);
                }
            }
        };
        sheet.show(ctx, &mut content);
        if !open || ctx.input(|i| i.key_pressed(Key::Escape)) {
            self.visible = false
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn concurrent_text() {
        let mut a = Replica::default();
        a.local("Привет 🙂");
        let mut b = Replica::default();
        b.merge(&a.encode()).unwrap();
        a.local("А · Привет 🙂");
        b.local("Привет 🙂 · Б");
        let (one, two) = (a.encode(), b.encode());
        a.merge(&two).unwrap();
        b.merge(&one).unwrap();
        assert_eq!(a.text, b.text);
        assert_eq!(a.text, "А · Привет 🙂 · Б");
        b.local("Заметка");
        assert_eq!(b.text, "Заметка");
    }
    #[test]
    fn two_clients() {
        let root = std::env::temp_dir();
        let mut a = Sharing {
            folder: root.display().to_string(),
            ..Default::default()
        };
        let mut x = Book::default();
        x.pages[0].text = "Один".into();
        a.begin(&x, true).unwrap();
        let ctx = Context::default();
        let pump = |a: &mut Sharing, x: &mut Book| {
            for _ in 0..150 {
                a.tick(x, &ctx);
                if a.state.as_ref().is_some_and(|s| s.ready && s.pending == 0) {
                    return;
                }
                thread::sleep(Duration::from_millis(10))
            }
            panic!("{}", a.message)
        };
        pump(&mut a, &mut x);
        let path = a.state.as_ref().unwrap().location.clone();
        let mut b = Sharing {
            folder: path.display().to_string(),
            ..Default::default()
        };
        let mut y = Book::default();
        b.begin(&y, false).unwrap();
        pump(&mut b, &mut y);
        assert_eq!(y.pages[y.active].text, "Один");
        x.pages[0].text = "А Один".into();
        y.pages[y.active].text = "Один Б".into();
        a.tick(&mut x, &ctx);
        b.tick(&mut y, &ctx);
        for _ in 0..180 {
            thread::sleep(Duration::from_millis(10));
            a.tick(&mut x, &ctx);
            b.tick(&mut y, &ctx);
            if x.pages[0].text == y.pages[y.active].text {
                break;
            }
        }
        assert_eq!(x.pages[0].text, "А Один Б");
        assert_eq!(x.pages[0].text, y.pages[y.active].text);
        a.finish();
        b.finish();
        fs::remove_dir_all(path).unwrap()
    }
}
