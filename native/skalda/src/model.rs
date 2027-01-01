use serde::{Deserialize, Serialize};
use std::{
    fs,
    io::{self, Write},
    path::{Path, PathBuf},
};

#[derive(Clone, Default, Serialize, Deserialize)]
pub struct Page {
    pub title: String,
    pub text: String,
    pub favorite: bool,
    pub deleted: bool,
    pub cover: usize,
    #[serde(default)]
    pub background: usize,
    #[serde(default)]
    pub emoji: Option<char>,
    #[serde(default)]
    pub assets: Vec<crate::media::Asset>,
    #[serde(default)]
    pub drawing: Option<crate::ink::Drawing>,
    #[serde(default)]
    pub photo: Option<usize>,
    pub parent: Option<usize>,
    #[serde(default)]
    pub position: Option<usize>,
    pub visited: u64,
    #[serde(default)]
    pub history: Vec<crate::journal::Revision>,
    #[serde(default)]
    pub threads: Vec<crate::journal::Thread>,
    #[serde(default)]
    pub tracker: Option<crate::tasks::Tracker>,
}
impl Page {
    pub fn name(&self) -> &str {
        if self.title.trim().is_empty() {
            "Без названия"
        } else {
            &self.title
        }
    }
}
#[derive(Clone, Serialize, Deserialize)]
pub struct Book {
    pub pages: Vec<Page>,
    pub active: usize,
    pub tabs: Vec<usize>,
    #[serde(default)]
    pub matte: bool,
    #[serde(default)]
    pub mica: bool,
    #[serde(default)]
    pub smooth_paper: bool,
    pub dark: bool,
    #[serde(default)]
    pub system_theme: bool,
    #[serde(default)]
    pub language: usize,
    pub wide: bool,
    pub accent: usize,
}
impl Default for Book {
    fn default() -> Self {
        let mut pages:Vec<Page>=[("Начало работы","Все заметки хранятся на этом компьютере. Начните с короткого списка или откройте новую страницу.\n\n## Попробуйте\n- [ ] Создать страницу с помощью Ctrl+N\n- [ ] Добавить важное в избранное\n- [ ] Найти заметку через Ctrl+P",1,None),
 ("Идеи","## Вдохновение\n\nЗдесь можно собрать ссылки, мысли и планы.",2,None),
 ("План на неделю","## В работе\n- [ ] Разобрать заметки\n- [ ] Подготовить материалы\n- [x] Составить план",0,None),
 ("Список чтения","## Книги\n- [ ] Выбрать следующую книгу",3,Some(1))].into_iter().map(|(title,text,cover,parent)|Page{title:title.into(),text:text.into(),cover,parent,..Page::default()}).collect();
        pages.push(Page {
            title: "Трекер задач".into(),
            tracker: Some(crate::tasks::Tracker::new(true)),
            ..Default::default()
        });
        pages[0].emoji = Some('👋');
        Self {
            pages,
            active: 0,
            tabs: vec![0, 1, 2],
            matte: false,
            mica: false,
            smooth_paper: false,
            dark: false,
            system_theme: false,
            language: 0,
            wide: false,
            accent: 0,
        }
    }
}
impl Book {
    pub fn open(&mut self, id: usize) {
        if self.pages.get(id).is_none_or(|p| p.deleted) {
            return;
        }
        if !self.tabs.contains(&id) {
            self.tabs.push(id)
        }
        self.active = id;
        self.pages[id].visited = self
            .pages
            .iter()
            .map(|p| p.visited)
            .max()
            .unwrap_or_default()
            .saturating_add(1)
    }
    pub fn create(&mut self, parent: Option<usize>) {
        let id = self.pages.len();
        self.pages.push(Page {
            parent,
            ..Page::default()
        });
        self.open(id)
    }
    pub fn close(&mut self, id: usize, trash: bool) {
        if trash {
            self.pages[id].deleted = true
        }
        let index = self.tabs.iter().position(|&i| i == id).unwrap_or_default();
        if !trash && self.tabs.len() == 1 {
            return;
        }
        self.tabs.retain(|&i| i != id);
        if self.active == id {
            if let Some(&next) = self.tabs.get(index).or(self.tabs.last()) {
                self.open(next)
            } else if let Some(i) = self.pages.iter().position(|p| !p.deleted) {
                self.open(i)
            } else {
                self.create(None)
            }
        }
    }
    pub fn listing(&self, mode: usize, query: &str) -> Vec<(usize, usize)> {
        let q = query.trim().to_lowercase();
        let mut list = Vec::new();
        let mut children = vec![vec![]; self.pages.len()];
        for (i, p) in self.pages.iter().enumerate() {
            if p.deleted != (mode == 3)
                || mode == 1 && !p.favorite
                || mode == 2 && p.visited == 0 && self.active != i
            {
                continue;
            }
            if !q.is_empty()
                && !p.name().to_lowercase().contains(&q)
                && !p.text.to_lowercase().contains(&q)
                && !p
                    .tracker
                    .as_ref()
                    .is_some_and(|t| t.markdown().to_lowercase().contains(&q))
            {
                continue;
            }
            if mode == 0
                && q.is_empty()
                && let Some(parent) = p.parent
                && parent < self.pages.len()
                && !self.pages[parent].deleted
            {
                children[parent].push(i)
            } else {
                list.push((i, 0))
            }
        }
        if mode == 2 {
            list.sort_by_key(|&(i, _)| std::cmp::Reverse(self.pages[i].visited))
        }
        if mode != 0 || !q.is_empty() {
            return list;
        }
        let rank = |i: usize| self.pages[i].position.unwrap_or(usize::MAX);
        list.sort_by_key(|&(i, _)| rank(i));
        for group in &mut children {
            group.sort_by_key(|&i| rank(i))
        }
        list.reverse();
        let mut result = vec![];
        while let Some((id, d)) = list.pop() {
            result.push((id, d));
            list.extend(children[id].iter().rev().map(|&i| (i, d + 1)));
        }
        result
    }
    fn valid_tree(&self) -> bool {
        let mut mark = vec![0; self.pages.len()];
        for i in 0..self.pages.len() {
            let mut cur = Some(i);
            while let Some(n) = cur {
                if n >= mark.len() || mark[n] == i + 1 {
                    return false;
                }
                if mark[n] != 0 {
                    break;
                }
                mark[n] = i + 1;
                cur = self.pages[n].parent;
            }
        }
        true
    }
    pub fn relocate(&mut self, source: usize, target: usize, side: i8) -> bool {
        if source == target || source >= self.pages.len() || target >= self.pages.len() {
            return false;
        }
        let parent = if side == 0 {
            Some(target)
        } else {
            self.pages[target].parent
        };
        let mut cur = parent;
        while let Some(n) = cur {
            if source == n {
                return false;
            }
            cur = self.pages[n].parent;
        }
        let mut group: Vec<_> = self
            .pages
            .iter()
            .enumerate()
            .filter_map(|(i, p)| (i != source && p.parent == parent).then_some(i))
            .collect();
        group.sort_by_key(|&i| self.pages[i].position.unwrap_or(usize::MAX));
        let pos = group
            .iter()
            .position(|&i| i == target)
            .map_or(group.len(), |j| j + usize::from(side > 0));
        group.insert(pos, source);
        self.pages[source].parent = parent;
        for (j, i) in group.into_iter().enumerate() {
            self.pages[i].position = Some(j)
        }
        true
    }
    pub fn read(path: &Path) -> io::Result<Self> {
        let raw = match fs::read(path) {
            Ok(raw) => raw,
            Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(Self::default()),
            Err(e) => return Err(e),
        };
        let book: Self = serde_json::from_slice(&raw)?;
        if !book.valid_tree()
            || !book.tabs.contains(&book.active)
            || book
                .tabs
                .iter()
                .any(|&i| book.pages.get(i).is_none_or(|p| p.deleted))
            || book.language >= 12
            || book.accent >= 8
            || book.pages.iter().any(|p| p.background >= 12)
            || book.pages.iter().any(|p| {
                p.cover > 3
                    || p.history.iter().any(|r| !r.valid())
                    || p.tracker.as_ref().is_some_and(|t| !t.valid())
            })
        {
            return Err(io::Error::other("Некорректное состояние хранилища"));
        }
        Ok(book)
    }
    pub fn save(&self, path: &Path) -> io::Result<()> {
        let tmp = path.with_extension("tmp");
        let mut out = fs::File::create(&tmp)?;
        serde_json::to_writer(&mut out, self)?;
        out.flush()?;
        out.sync_all()?;
        drop(out);
        if path.exists() {
            fs::copy(path, path.with_extension("bak"))?;
        }
        fs::rename(tmp, path)
    }
}
pub fn migrate(base: &Path, path: &Path) -> io::Result<()> {
    if path.try_exists()? {
        return Ok(());
    }
    for src in ["SkaldaRust-R2", "SkaldaRust"] {
        let old = base.join(src);
        let source = old.join("workspace.json");
        if !source.try_exists()? {
            continue;
        }
        let book = Book::read(&source)?;
        if old.join("Files").try_exists()? {
            let dst = path.parent().unwrap().join("Files");
            fs::create_dir_all(&dst)?;
            for item in fs::read_dir(old.join("Files"))? {
                let item = item?;
                if !item.file_type()?.is_file()
                    || !crate::media::valid_key(&item.file_name().to_string_lossy())
                {
                    continue;
                }
                let target = dst.join(item.file_name());
                if target.try_exists()? {
                    if fs::read(&target)? != fs::read(item.path())? {
                        return Err(io::Error::other(
                            "В папке R3 уже есть другое вложение с таким именем",
                        ));
                    }
                    continue;
                }
                let staging = dst.join(format!("{}.partial", crate::relations::uid()));
                let mut file = fs::File::create_new(&staging)?;
                let copied = (|| -> io::Result<()> {
                    io::copy(&mut fs::File::open(item.path())?, &mut file)?;
                    file.sync_all()?;
                    drop(file);
                    fs::rename(&staging, target)
                })();
                if let Err(e) = copied {
                    let _ = fs::remove_file(staging);
                    return Err(e);
                }
            }
        }
        book.save(path)?;
        break;
    }
    Ok(())
}
pub fn workspace() -> io::Result<(PathBuf, fs::File)> {
    let dir = if let Some(custom) = std::env::var_os("SKALDA_RUST_HOME") {
        PathBuf::from(custom)
    } else {
        PathBuf::from(
            std::env::var_os("LOCALAPPDATA").ok_or_else(|| io::Error::other("LOCALAPPDATA"))?,
        )
        .join("SkaldaRust-R3")
    };
    fs::create_dir_all(&dir)?;
    let lock = fs::OpenOptions::new()
        .create(true)
        .truncate(false)
        .write(true)
        .open(dir.join("workspace.lock"))?;
    lock.try_lock()
        .map_err(|_| io::Error::other("Хранилище уже открыто в другом окне"))?;
    Ok((dir.join("workspace.json"), lock))
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn move_tree() {
        let mut b = Book::default();
        assert!(b.relocate(0, 3, 0));
        assert!(!b.relocate(1, 0, 0));
        assert!(b.valid_tree());
        assert_eq!(b.listing(0, "")[2], (0, 2));
        assert!(b.relocate(0, 4, 1));
        assert_eq!(b.listing(0, "").last(), Some(&(0, 0)));
        b.pages[1].parent = Some(3);
        assert!(!b.valid_tree());
    }
    #[test]
    fn trash_never_orphans_editor() {
        let mut b = Book::default();
        for i in 0..5 {
            b.close(i, true)
        }
        assert_eq!(b.active, 5);
        assert_eq!(b.tabs, vec![5]);
        assert_eq!(b.listing(3, "").len(), 5);
    }
    #[test]
    fn hierarchy_and_search() {
        let mut b = Book::default();
        assert_eq!(b.listing(0, ""), [(0, 0), (1, 0), (3, 1), (2, 0), (4, 0)]);
        b.close(1, true);
        assert_eq!(b.listing(0, "КНИГУ"), [(3, 0)]);
    }
    #[test]
    fn migration_preserves_both_versions() {
        let base = std::env::temp_dir().join(crate::relations::uid());
        let src = base.join("SkaldaRust-R2");
        let dst = base.join("SkaldaRust-R3");
        fs::create_dir_all(src.join("Files")).unwrap();
        fs::create_dir_all(&dst).unwrap();
        let old = src.join("workspace.json");
        let new = dst.join("workspace.json");
        let mut book = Book::default();
        book.pages[0].title = "Исходник".into();
        book.save(&old).unwrap();
        fs::write(src.join("Files/1234.pdf"), b"doc").unwrap();
        migrate(&base, &new).unwrap();
        assert_eq!(fs::read(dst.join("Files/1234.pdf")).unwrap(), b"doc");
        let mut b = Book::read(&new).unwrap();
        assert_eq!(b.pages[0].title, "Исходник");
        b.pages[0].title = "Изменено".into();
        b.save(&new).unwrap();
        migrate(&base, &new).unwrap();
        assert_eq!(Book::read(&new).unwrap().pages[0].title, "Изменено");
        assert_eq!(Book::read(&old).unwrap().pages[0].title, "Исходник");
        fs::remove_dir_all(base).unwrap();
    }
    #[test]
    fn save_and_reopen() {
        let p = std::env::temp_dir().join(format!("skalda-{}-test.json", std::process::id()));
        let mut b = Book::default();
        b.create(None);
        b.pages[5].text = "строка 🐳".into();
        b.save(&p).unwrap();
        assert_eq!(Book::read(&p).unwrap().pages[5].text, b.pages[5].text);
        fs::remove_file(p).unwrap();
    }
}
