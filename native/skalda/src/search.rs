//! Ephemeral FTS5 index. DB and statement handles stay on the UI thread.
use crate::model::{Book, Page};
use std::ffi::{CStr, c_char, c_int, c_void};
use std::ptr::{null, null_mut};
type Handle = *mut c_void;
#[link(name = "winsqlite3", kind = "raw-dylib")]
unsafe extern "C" {
    fn sqlite3_open_v2(
        name: *const c_char,
        db: *mut Handle,
        flags: c_int,
        vfs: *const c_char,
    ) -> c_int;
    fn sqlite3_close(db: Handle) -> c_int;
    fn sqlite3_prepare_v2(
        db: Handle,
        sql: *const c_char,
        n: c_int,
        stmt: *mut Handle,
        tail: *mut *const c_char,
    ) -> c_int;
    fn sqlite3_bind_text(
        stmt: Handle,
        i: c_int,
        s: *const c_char,
        n: c_int,
        destroy: Option<unsafe extern "C" fn(*mut c_void)>,
    ) -> c_int;
    fn sqlite3_step(stmt: Handle) -> c_int;
    fn sqlite3_finalize(stmt: Handle) -> c_int;
    fn sqlite3_column_int(stmt: Handle, i: c_int) -> c_int;
    fn sqlite3_column_text(stmt: Handle, i: c_int) -> *const c_char;
}
pub struct Index(pub(crate) Handle);
impl Drop for Index {
    fn drop(&mut self) {
        unsafe {
            sqlite3_close(self.0);
        }
    }
}
struct Statement(Handle);
impl Drop for Statement {
    fn drop(&mut self) {
        unsafe {
            sqlite3_finalize(self.0);
        }
    }
}
pub type Hits = Vec<(usize, String)>;
impl Index {
    pub(crate) fn execute(&self, sql: &CStr, params: &[&str]) -> Option<Hits> {
        let mut stmt = null_mut();
        // Static bindings point into params. Finalize the statement before any input can drop.
        unsafe {
            if sqlite3_prepare_v2(self.0, sql.as_ptr(), -1, &mut stmt, null_mut()) != 0 {
                return None;
            }
            let stmt = Statement(stmt);
            for (i, s) in params.iter().enumerate() {
                if sqlite3_bind_text(
                    stmt.0,
                    i as i32 + 1,
                    s.as_ptr().cast(),
                    s.len().try_into().ok()?,
                    None,
                ) != 0
                {
                    return None;
                }
            }
            let mut rows = vec![];
            loop {
                match sqlite3_step(stmt.0) {
                    101 => return Some(rows),
                    100 => {
                        let p = sqlite3_column_text(stmt.0, 1);
                        if p.is_null() {
                            return None;
                        }
                        rows.push((
                            sqlite3_column_int(stmt.0, 0) as usize,
                            CStr::from_ptr(p)
                                .to_string_lossy()
                                .replace(['\n', '\r'], " "),
                        ))
                    }
                    _ => return None,
                }
            }
        }
    }
    pub(crate) fn memory() -> Option<Self> {
        let mut db = null_mut();
        let code = unsafe { sqlite3_open_v2(c":memory:".as_ptr(), &mut db, 6, null()) };
        let index = Self(db);
        if code != 0 {
            return None;
        }
        Some(index)
    }
    pub fn build(book: &Book) -> Option<Self> {
        let index = Self::memory()?;
        index.execute(c"CREATE VIRTUAL TABLE docs USING fts5(title,body,tokenize='unicode61 remove_diacritics 2')",&[])?;
        index.execute(c"BEGIN", &[])?;
        for (i, p) in book.pages.iter().enumerate() {
            index.execute(
                c"INSERT INTO docs(rowid,title,body) VALUES(?,?,?)",
                &[&(i + 1).to_string(), p.name(), &contents(p)],
            )?;
        }
        index.execute(c"COMMIT", &[])?;
        Some(index)
    }
    pub fn find(&self, text: &str, book: &Book, mode: usize) -> Option<Hits> {
        let query = text
            .split(|c: char| !c.is_alphanumeric() && c != '_')
            .filter(|v| !v.is_empty())
            .take(32)
            .map(|w| format!("\"{w}\"*"))
            .collect::<Vec<_>>()
            .join(" ");
        if query.is_empty() {
            return None;
        }
        let mut hits=self.execute(c"SELECT rowid-1,snippet(docs,1,char(1),char(2),'…',10) FROM docs WHERE docs MATCH ? ORDER BY bm25(docs,8.0,1.0),rowid",&[&query])?;
        hits.retain(|(id, _)| {
            book.pages.get(*id).is_some_and(|p| {
                p.deleted == (mode == 3)
                    && (mode != 1 || p.favorite)
                    && (mode != 2 || p.visited > 0 || *id == book.active)
            })
        });
        Some(hits)
    }
}
fn contents(p: &Page) -> String {
    let mut value = p.text.clone();
    if let Some(t) = &p.tracker {
        value.push('\n');
        value.push_str(&t.markdown());
        for row in &t.tasks {
            for v in row.fields.values() {
                value.push('\n');
                value.push_str(v)
            }
        }
    }
    for thread in &p.threads {
        for m in &thread.messages {
            value.push('\n');
            value.push_str(&m.body)
        }
    }
    for a in &p.assets {
        value.push('\n');
        value.push_str(&a.name)
    }
    value
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn prefix_search() {
        let mut b = Book::default();
        b.pages[2].text = "Заметка о café".into();
        let Some(idx) = Index::build(&b) else { return };
        assert_eq!(idx.find("cafe ЗАМЕ", &b, 0).unwrap()[0].0, 2);
        b.pages[2].deleted = true;
        assert!(idx.find("cafe", &b, 0).unwrap().is_empty());
        assert_eq!(idx.find("cafe", &b, 3).unwrap().len(), 1);
        if let Some(db) = std::env::var_os("SKALDA_RUST_SEED") {
            b.pages = crate::import::read(PathBuf::from(db).as_path()).unwrap();
            let start = std::time::Instant::now();
            let index = Index::build(&b).unwrap();
            let built = start.elapsed();
            let start = std::time::Instant::now();
            for _ in 0..100 {
                assert!(!index.find("big page", &b, 0).unwrap().is_empty());
            }
            println!("FTS5 build {:?}, 100 queries {:?}", built, start.elapsed());
        }
    }
    use std::path::PathBuf;
}
