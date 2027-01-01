//! C7 exchange files are data only. Rebuild the subset read by the DB importer
//! in an isolated in-memory connection with fixed statements and bound values.
use super::*;
use serde_json::Value;
use std::{
    fs,
    io::{Read, Write},
    path::PathBuf,
};

struct Stage(PathBuf);
impl Drop for Stage {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}
fn load(path: &Path, destination: &Path) -> Result<Vec<Page>, Box<dyn std::error::Error>> {
    let mut zip = zip::ZipArchive::new(fs::File::open(path)?)?;
    if zip.index_for_name("skalda.json").is_none() {
        return crate::transfer::import(path);
    }
    if zip.len() > 50000 {
        return Err("Слишком много файлов в архиве".into());
    }
    let mut raw = Vec::new();
    zip.by_name("skalda.json")?
        .take((64 << 20) + 1)
        .read_to_end(&mut raw)?;
    if raw.len() > 64 << 20 {
        return Err("skalda.json больше 64 МиБ".into());
    }
    let doc: Value = serde_json::from_slice(raw.strip_prefix(&[239, 187, 191]).unwrap_or(&raw))?;
    drop(raw);
    if doc["format"] != "skalda-export" || doc["version"] != 1 {
        return Err("Неизвестная версия экспорта Skalda".into());
    }
    let db = crate::search::Index::memory().ok_or("Недоступна SQLite")?;
    let run = |sql: &CStr, params: &[&str]| {
        db.execute(sql, params)
            .ok_or("Ошибка структуры архива Skalda")
    };
    for sql in [
        c"CREATE TABLE blocks(id TEXT PRIMARY KEY,type,parent_id,page_id,sort_key,content,props,deleted_at)",
        c"CREATE INDEX parents ON blocks(page_id)",
        c"CREATE TABLE pages(id TEXT PRIMARY KEY,title,favorite_key,cover)",
        c"CREATE TABLE db_properties(database_id,id,name,type,config,sort_key)",
        c"CREATE TABLE db_values(page_id,property_id,value)",
        c"CREATE TABLE comment_threads(id,page_id,status,quoted_text,created_at INTEGER)",
        c"CREATE TABLE comments(id,thread_id,author_name,body,created_at INTEGER,deleted INTEGER)",
        c"CREATE TABLE snapshots(page_id,created_at INTEGER,payload BLOB)",
        c"BEGIN"
    ]{run(sql,&[])?;}
    let mut left = 500_000usize;
    for root in doc["roots"].as_array().ok_or("Нет разделов")? {
        for b in root["blocks"].as_array().ok_or("Нет блоков")? {
            left = left.checked_sub(1).ok_or("Превышен лимит записей")?;
            let s = |k: &str| b[k].as_str().unwrap_or_default();
            if s("id").is_empty() {
                return Err("Нет идентификатора блока".into());
            }
            let is_root = b["id"] == root["root"];
            run(
                c"INSERT INTO blocks VALUES(?,?,?,?,?,?,?,NULL)",
                &[
                    s("id"),
                    s("type"),
                    if is_root { "" } else { s("parent") },
                    if is_root { "" } else { s("page") },
                    s("sort"),
                    s("content"),
                    s("props"),
                ],
            )?;
        }
        let tables = &root["tables"];
        for (table, keys, sql) in [
            (
                "pages",
                "id title favorite_key cover",
                c"INSERT INTO pages VALUES(?,?,nullif(?,''),?)",
            ),
            (
                "db_properties",
                "database_id id name type config sort_key",
                c"INSERT INTO db_properties VALUES(?,?,?,?,?,?)",
            ),
            (
                "db_values",
                "page_id property_id value",
                c"INSERT INTO db_values VALUES(?,?,?)",
            ),
            (
                "comment_threads",
                "id page_id status quoted_text created_at",
                c"INSERT INTO comment_threads VALUES(?,?,?,?,?)",
            ),
            (
                "comments",
                "id thread_id author_name body created_at deleted",
                c"INSERT INTO comments VALUES(?,?,?,?,?,coalesce(nullif(?,''),0))",
            ),
        ] {
            for row in tables[table].as_array().into_iter().flatten() {
                left = left.checked_sub(1).ok_or("Превышен лимит записей")?;
                let values: Vec<String> = keys
                    .split_whitespace()
                    .map(|k| match &row[k] {
                        Value::Null => String::new(),
                        Value::String(s) => s.clone(),
                        v => v.to_string(),
                    })
                    .collect();
                run(sql, &values.iter().map(String::as_str).collect::<Vec<_>>())?;
            }
        }
        for r in tables["snapshots"].as_array().into_iter().flatten() {
            let Some(payload) = r["payload"].as_str() else {
                continue;
            };
            if payload.len() > 8 << 20 {
                continue;
            }
            let mut writer = flate2::write::GzEncoder::new(vec![], flate2::Compression::fast());
            writer.write_all(payload.as_bytes())?;
            // Only locally encoded hex digits enter the binary literal.
            use std::fmt::Write as _;
            let mut sql = String::from("INSERT INTO snapshots VALUES(?,?,X'");
            for b in writer.finish()? {
                write!(sql, "{b:02X}")?;
            }
            sql.push_str("')");
            run(
                &CString::new(sql)?,
                &[
                    r["page_id"].as_str().unwrap_or_default(),
                    &r["created_at"].to_string(),
                ],
            )?;
        }
    }
    run(c"COMMIT", &[])?;
    let dir = std::env::temp_dir().join(format!("Skalda-{}", crate::relations::uid()));
    fs::create_dir(&dir)?;
    let stage = Stage(dir);
    let mut remaining = 512u64 << 20;
    for i in 0..zip.len() {
        let mut file = zip.by_index(i)?;
        let Some((hash, ext)) = file
            .name()
            .strip_prefix("assets/")
            .and_then(|v| v.split_once('.'))
        else {
            continue;
        };
        if hash.len() != 64
            || !hash.bytes().all(|b| b.is_ascii_hexdigit())
            || !crate::media::supported(&ext.to_ascii_lowercase())
        {
            continue;
        }
        let dir = stage.0.join("assets").join(&hash[..2]);
        fs::create_dir_all(&dir)?;
        let mut out = fs::File::create_new(dir.join(format!("{hash}.{ext}")))?;
        let limit = remaining.min(128 << 20);
        let copied = std::io::copy(&mut file.by_ref().take(limit + 1), &mut out)?;
        if copied > limit {
            return Err("Превышен лимит размера вложений".into());
        }
        remaining -= copied;
    }
    Ok(read_connection(
        db.0,
        &stage.0.join("skalda.json"),
        Some(destination),
    )?)
}
pub fn read(path: &Path, destination: &Path) -> Result<Vec<Page>, String> {
    load(path, destination).map_err(|e| e.to_string())
}
#[test]
fn c7_zip() {
    let dir = std::env::temp_dir().join(crate::relations::uid());
    fs::create_dir(&dir).unwrap();
    let tmp = Stage(dir);
    let path = tmp.0.join("test.skalda.zip");
    let mut z = zip::ZipWriter::new(fs::File::create(&path).unwrap());
    let opts = zip::write::SimpleFileOptions::default();
    z.start_file("skalda.json", opts).unwrap();
    let h = "b".repeat(64);
    let snapshot = serde_json::json!({"v":1,"meta":{"Title":"Прошлое"},"blocks":[]});
    let doc = serde_json::json!({"version":1,"format":"skalda-export","roots":[{"root":"p","blocks":[
        {"id":"p","type":"page","page":"old"},
        {"id":"b","type":"heading_1","parent":"p","page":"p","content":"[{\"t\":\"Привет\"}]"},
        {"id":"media","type":"file","page":"p","parent":"p","props":serde_json::json!({"src":format!("asset:{h}"),"name":"a.pdf"}).to_string()},
        {"id":"sub","type":"page","parent":"p","page":"p"}
    ],"tables":{"pages":[{"id":"p","title":"O'Brien","cover":format!("asset:{h}")},{"id":"sub","title":"Дочерняя"}],
    "snapshots":[{"page_id":"p","created_at":1700000000000i64,"payload":snapshot.to_string()}]}}]});
    z.write_all(doc.to_string().as_bytes()).unwrap();
    z.start_file(format!("assets/{h}.pdf"), opts).unwrap();
    z.write_all(b"%PDF-1.6").unwrap();
    z.finish().unwrap();
    let mut pages = read(&path, &tmp.0.join("workspace.json")).unwrap();
    assert_eq!(pages.len(), 2);
    assert_eq!(pages[1].parent, Some(0));
    assert_eq!(pages[0].title, "O'Brien");
    assert_eq!(pages[0].text, "# Привет");
    assert_eq!(pages[0].history.len(), 1);
    assert_eq!(pages[0].assets[0].name, "a.pdf");
    pages[0].restore(0);
    assert_eq!(pages[0].title, "Прошлое");
    pages[0].restore(0);
    assert_eq!(pages[0].text, "# Привет");
}
