//! Read-only projection of a Skalda vault. No SQL derived from user input.
use crate::model::Page;
use std::{
    ffi::{CStr, CString, c_char, c_int, c_void},
    path::Path,
    ptr,
};
type Db = *mut c_void;
type Callback = unsafe extern "C" fn(Db, c_int, *mut *mut c_char, *mut *mut c_char) -> c_int;
#[link(name = "winsqlite3", kind = "raw-dylib")]
unsafe extern "C" {
    fn sqlite3_open_v2(path: *const c_char, db: *mut Db, flags: c_int, vfs: *const c_char)
    -> c_int;
    fn sqlite3_exec(
        db: Db,
        sql: *const c_char,
        cb: Callback,
        arg: Db,
        err: *mut *mut c_char,
    ) -> c_int;
    fn sqlite3_close(db: Db) -> c_int;
}
struct Connection(Db);
impl Drop for Connection {
    fn drop(&mut self) {
        unsafe {
            sqlite3_close(self.0);
        }
    }
}
struct Node {
    id: String,
    kind: String,
    props: serde_json::Value,
    text: String,
}
#[derive(Default)]
struct Rows {
    nodes: std::collections::HashMap<String, Vec<Node>>,
    covers: Vec<String>,
    pages: Vec<Page>,
    links: Vec<(String, String)>,
    last: String,
    bytes: usize,
}
unsafe extern "C" fn row(arg: Db, n: c_int, v: *mut *mut c_char, _: *mut *mut c_char) -> c_int {
    if n != 10 || v.is_null() {
        return 1;
    }
    // sqlite3_exec is synchronous. Values are valid only inside this callback.
    let result = unsafe { &mut *arg.cast::<Rows>() };
    let get = |i: usize| {
        let p = unsafe { *v.add(i) };
        if p.is_null() {
            String::new()
        } else {
            unsafe { CStr::from_ptr(p) }.to_string_lossy().into_owned()
        }
    };
    let id = get(0);
    if id != result.last || result.pages.is_empty() {
        if result.pages.len() >= 100_000 {
            return 1;
        }
        let parent = get(6);
        result.bytes += parent.len() + id.len();
        result.links.push((id.clone(), parent));
        result.last = id;
        let title = get(1);
        result.bytes += title.len();
        if result.bytes > 96 * 1024 * 1024 {
            return 1;
        }
        result.covers.push(get(9));
        result.pages.push(Page {
            title,
            favorite: get(2) == "1",
            ..Page::default()
        });
    }
    let kind = get(3);
    if kind.is_empty() {
        return 0;
    }
    let text = get(4);
    let props = get(5);
    result.bytes += text.len() + props.len() + get(7).len() + get(8).len() + 128;
    if result.bytes > 96 * 1024 * 1024 || result.pages.len() > 100_000 {
        return 1;
    }
    let mut parent = get(8);
    if parent.is_empty() {
        parent = result.last.clone()
    }
    result
        .nodes
        .entry(parent)
        .or_default()
        .push(parse_node(get(7), kind, &text, &props));
    0
}
fn parse_node(id: String, kind: String, text: &str, props: &str) -> Node {
    let spans = serde_json::from_str::<serde_json::Value>(text).unwrap_or_default();
    let mut plain: String = spans.as_array().into_iter().flatten().map(span).collect();
    if kind == "code" {
        let props = serde_json::from_str::<serde_json::Value>(props).unwrap_or_default();
        let lang = props["language"]
            .as_str()
            .or_else(|| props["lang"].as_str())
            .filter(|v| {
                v.chars()
                    .all(|c| c.is_ascii_alphanumeric() || "#-+".contains(c))
            })
            .unwrap_or("");
        let source: String = spans
            .as_array()
            .into_iter()
            .flatten()
            .filter_map(|s| s["t"].as_str())
            .collect();
        plain = format!("\x60\x60\x60{lang}\n{source}\n\x60\x60\x60");
    }
    if kind == "equation" {
        let props = serde_json::from_str::<serde_json::Value>(props).unwrap_or_default();
        plain = format!(
            "$$ {} $$",
            props["expression"]
                .as_str()
                .or_else(|| props["latex"].as_str())
                .unwrap_or(&plain)
        );
    }
    let prefix = match kind.as_str() {
        "toc" => "[toc]",
        "toggle" | "toggle_heading_1" | "toggle_heading_2" | "toggle_heading_3" => ">> ",
        "callout" => "! ",
        "numbered" => "1. ",
        "heading_1" => "# ",
        "heading_2" => "## ",
        "heading_3" => "### ",
        "bulleted" => "- ",
        "quote" => "> ",
        "divider" => "---",
        "todo" => {
            if serde_json::from_str::<serde_json::Value>(props).is_ok_and(|v| v["checked"] == true)
            {
                "- [x] "
            } else {
                "- [ ] "
            }
        }
        _ => "",
    };
    Node {
        id,
        kind,
        props: serde_json::from_str(props).unwrap_or_default(),
        text: format!("{prefix}{plain}"),
    }
}
#[cfg(test)]
pub fn read(path: &Path) -> Result<Vec<Page>, String> {
    read_into(path, None)
}
pub fn read_into(source: &Path, destination: Option<&Path>) -> Result<Vec<Page>, String> {
    let path = source;
    let path =
        CString::new(path.to_str().ok_or("Недопустимый путь")?).map_err(|e| e.to_string())?;
    let mut db = ptr::null_mut();
    let rc = unsafe { sqlite3_open_v2(path.as_ptr(), &mut db, 1, ptr::null()) };
    let db = Connection(db);
    if rc != 0 {
        return Err("Не удалось открыть базу для чтения".into());
    }
    read_connection(db.0, source, destination)
}
#[path = "archive.rs"]
pub mod archive;
fn read_connection(db: Db, source: &Path, destination: Option<&Path>) -> Result<Vec<Page>, String> {
    let sql = c"PRAGMA trusted_schema=OFF;
 SELECT p.id,p.title,p.favorite_key IS NOT NULL,c.type,c.content,c.props,b.page_id,c.id,c.parent_id,p.cover
 FROM pages p JOIN blocks b ON b.id=p.id LEFT JOIN blocks c ON c.page_id=p.id
 AND c.deleted_at IS NULL AND c.type NOT IN ('page','database')
 WHERE b.deleted_at IS NULL ORDER BY b.sort_key,p.id,c.sort_key,c.id";
    let mut data = Rows {
        nodes: Default::default(),
        covers: vec![],
        pages: vec![],
        links: vec![],
        last: String::new(),
        bytes: 0,
    };
    if unsafe {
        sqlite3_exec(
            db,
            sql.as_ptr(),
            row,
            (&mut data as *mut Rows).cast(),
            ptr::null_mut(),
        )
    } != 0
    {
        return Err("Не удалось прочитать страницы Skalda или превышен лимит импорта".into());
    }
    if data.pages.is_empty() {
        return Err("Нет страниц для импорта".into());
    }
    assemble(&mut data, source, destination)?;
    details(db, &mut data)?;
    history(db, &mut data)?;
    crate::relations::refresh(&mut data.pages);
    hierarchy(data.pages, data.links)
}
// Skalda page_id points at the nearest enclosing page, even inside a column.
fn hierarchy(pages: Vec<Page>, links: Vec<(String, String)>) -> Result<Vec<Page>, String> {
    let lookup: std::collections::HashMap<_, _> = links
        .iter()
        .enumerate()
        .map(|(i, (key, _))| (key.as_str(), i))
        .collect();
    let mut groups = vec![vec![]; pages.len()];
    let mut pending = Vec::new();
    for (i, (_, parent)) in links.iter().enumerate() {
        if !parent.is_empty()
            && let Some(&j) = lookup.get(parent.as_str())
        {
            groups[j].push(i)
        } else {
            pending.push((i, None))
        }
    }
    pending.reverse();
    let mut pages = pages;
    let mut result = Vec::with_capacity(pages.len());
    while let Some((id, parent)) = pending.pop() {
        let mut page = std::mem::take(&mut pages[id]);
        page.parent = parent;
        let next = result.len();
        result.push(page);
        pending.extend(groups[id].iter().rev().map(|&i| (i, Some(next))));
    }
    if result.len() != pages.len() {
        return Err("Обнаружен цикл во вложенности страниц".into());
    }
    Ok(result)
}
fn span(v: &serde_json::Value) -> String {
    let mut text = v["t"].as_str().unwrap_or_default().to_owned();
    let m = &v["marks"];
    for (name, mark) in [("code", "\x60"), ("i", "*"), ("b", "**"), ("s", "~~")] {
        if m[name] == true {
            text = format!("{mark}{text}{mark}");
        }
    }
    if v["mention"].is_string() {
        text = format!("[[{text}]]");
    }
    if let Some(link) = m["link"].as_str() {
        text = format!("[{text}]({link})");
    }
    text
}
struct Query<'a> {
    bytes: usize,
    apply: &'a mut dyn FnMut(Vec<String>),
}
unsafe extern "C" fn receive(arg: Db, n: c_int, v: *mut *mut c_char, _: *mut *mut c_char) -> c_int {
    if v.is_null() || !(1..=16).contains(&n) {
        return 1;
    }
    let q = unsafe { &mut *arg.cast::<Query>() };
    let mut values = Vec::new();
    for i in 0..n as usize {
        let p = unsafe { *v.add(i) };
        let value = if p.is_null() {
            String::new()
        } else {
            unsafe { CStr::from_ptr(p) }.to_string_lossy().into_owned()
        };
        q.bytes += value.len() + 24;
        if q.bytes > 128 * 1024 * 1024 {
            return 1;
        }
        values.push(value);
    }
    (q.apply)(values);
    0
}
fn query(db: Db, sql: &CStr, mut apply: impl FnMut(Vec<String>)) -> Result<(), String> {
    let mut q = Query {
        bytes: 0,
        apply: &mut apply,
    };
    if unsafe {
        sqlite3_exec(
            db,
            sql.as_ptr(),
            receive,
            (&mut q as *mut Query).cast(),
            ptr::null_mut(),
        )
    } != 0
    {
        return Err("Ошибка чтения данных C7 или превышен лимит импорта".into());
    }
    Ok(())
}
#[path = "snapshots.rs"]
mod snapshots;
use snapshots::history;
fn details(db: Db, data: &mut Rows) -> Result<(), String> {
    use crate::journal::{Message, Thread};
    use std::collections::HashMap;
    let ids: HashMap<_, _> = data
        .links
        .iter()
        .enumerate()
        .map(|(i, (key, _))| (key.as_str(), i))
        .collect();

    let mut columns = Vec::new();
    query(db, c"PRAGMA table_info(pages)", |r| {
        columns.push(r[1].clone())
    })?;
    if columns.iter().any(|k| k == "icon") && columns.iter().any(|k| k == "background") {
        query(db, c"SELECT id,icon,background FROM pages", |r| {
            if let Some(&i) = ids.get(r[0].as_str()) {
                let p = &mut data.pages[i];
                p.emoji = r[1].chars().next().filter(|c| *c >= '☀');
                p.background = [
                    "default", "cream", "sand", "peach", "rose", "lavender", "sky", "ocean",
                    "mint", "sage", "lemon", "graphite",
                ]
                .iter()
                .position(|k| *k == r[2])
                .unwrap_or_default();
            }
        })?;
    }
    for (page, key) in data.pages.iter_mut().zip(&data.covers) {
        page.cover = match key.as_str() {
            "cover:fjord-mist"
            | "cover:karelia-autumn"
            | "cover:pine-ridge"
            | "cover:misty-peaks"
            | "cover:ladoga-dusk"
            | "cover:white-nights"
            | "cover:tundra-moss" => 1,
            "cover:aurora-whisper" => 2,
            "cover:nordic-paper" | "cover:ochre-dunes" | "cover:sand-horizon" => 3,
            _ => 0,
        };
    }
    let mut tables = Vec::new();
    query(
        db,
        c"SELECT name FROM sqlite_master WHERE type='table'",
        |r| tables.push(r[0].clone()),
    )?;
    if tables.iter().any(|k| k == "comment_threads") {
        let mut last = None;
        let sql=c"SELECT t.page_id,t.id,t.status,t.quoted_text,c.author_name,c.body,strftime('%d.%m.%Y  ·  %H:%M:%S',c.created_at/1000,'unixepoch','localtime') FROM comment_threads t JOIN comments c ON c.thread_id=t.id WHERE c.deleted=0 ORDER BY t.created_at,t.id,c.created_at,c.id";
        query(db, sql, |r| {
            if let Some(&i) = ids.get(r[0].as_str()) {
                let threads = &mut data.pages[i].threads;
                if last.as_ref() != Some(&r[1]) {
                    threads.push(Thread {
                        quote: r[3].clone(),
                        resolved: r[2] == "resolved",
                        messages: vec![],
                    });
                    last = Some(r[1].clone());
                }
                if let Some(t) = threads.last_mut() {
                    t.messages.push(Message {
                        author: r[4].clone(),
                        body: r[5].clone(),
                        stamp: r[6].clone(),
                    });
                }
            }
        })?;
    }
    if !tables.iter().any(|k| k == "db_properties") {
        return Ok(());
    }
    let mut formulas = HashMap::<usize, std::collections::BTreeMap<String, String>>::new();
    let salt = crate::relations::uid();
    let mut column_names = HashMap::new();
    let mut schemas = HashMap::<usize, crate::relations::Schema>::new();
    let mut rules = vec![];
    let mut mirrors = vec![];
    let mut keys = HashMap::<usize, Vec<String>>::new();
    let mut matrices: HashMap<usize, Vec<Vec<String>>> = HashMap::new();
    let mut options = HashMap::<String, HashMap<String, String>>::new();
    let sql=c"SELECT d.database_id,d.id,d.name,d.type,d.config FROM db_properties d ORDER BY d.database_id,d.sort_key,d.id";
    query(db, sql, |r| {
        let Some(&i) = ids.get(r[0].as_str()) else {
            return;
        };
        schemas
            .entry(i)
            .or_default()
            .property_types
            .insert(r[2].clone(), r[3].clone());
        if r[3] == "title" {
            column_names.insert(r[1].clone(), "Название".to_string());
            matrices
                .entry(i)
                .or_insert_with(|| vec![vec!["Название".into()]]);
            return;
        }
        column_names.insert(r[1].clone(), r[2].clone());
        if let Ok(cfg) = serde_json::from_str::<serde_json::Value>(&r[4]) {
            if r[3] == "relation"
                && let Some(target) = cfg["database"].as_str()
            {
                if let Some(peer) = cfg["synced_property"].as_str() {
                    mirrors.push((i, r[2].clone(), peer.to_owned()));
                }
                schemas
                    .entry(i)
                    .or_default()
                    .targets
                    .insert(r[2].clone(), format!("{salt}/{target}"));
            }
            if r[3] == "rollup" {
                rules.push((i, r[2].clone(), cfg));
            }
        }
        if r[3] == "formula"
            && let Ok(v) = serde_json::from_str::<serde_json::Value>(&r[4])
            && let Some(expr) = v["expression"].as_str()
        {
            formulas
                .entry(i)
                .or_default()
                .insert(r[2].clone(), expr.into());
        }
        matrices
            .entry(i)
            .or_insert_with(|| vec![vec!["Название".into()]])[0]
            .push(r[2].clone());
        if let Ok(v) = serde_json::from_str::<serde_json::Value>(&r[4])
            && let Some(opts) = v["options"].as_array()
        {
            options.insert(
                r[1].clone(),
                opts.iter()
                    .filter_map(|o| Some((o["id"].as_str()?.into(), o["name"].as_str()?.into())))
                    .collect(),
            );
        }
    })?;
    let mut prev = None;
    let sql=c"SELECT b.page_id,b.id,p.title,d.id,v.value,d.type FROM blocks b JOIN pages p ON p.id=b.id JOIN blocks a ON a.id=b.page_id AND a.type='database' LEFT JOIN db_properties d ON d.database_id=a.id AND d.type!='title' LEFT JOIN db_values v ON v.page_id=b.id AND v.property_id=d.id WHERE b.deleted_at IS NULL ORDER BY b.page_id,b.sort_key,b.id,d.sort_key,d.id";
    query(db, sql, |r| {
        let Some(&i) = ids.get(r[0].as_str()) else {
            return;
        };
        let m = matrices
            .entry(i)
            .or_insert_with(|| vec![vec!["Название".into()]]);
        if prev.as_ref() != Some(&r[1]) {
            keys.entry(i).or_default().push(format!("{salt}/{}", r[1]));
            m.push(vec![r[2].clone()]);
            prev = Some(r[1].clone());
        }
        if r[3].is_empty() {
            return;
        }
        let val = serde_json::from_str::<serde_json::Value>(&r[4]).unwrap_or_default();
        let label = |s: &str| {
            options
                .get(&r[3])
                .and_then(|opts| opts.get(s))
                .cloned()
                .unwrap_or_else(|| s.to_owned())
        };
        let value = if r[5] == "text"
            && let Some(spans) = val.as_array()
        {
            spans
                .iter()
                .filter_map(|v| v["t"].as_str())
                .collect::<String>()
        } else if r[5] == "date"
            && let (Some(a), Some(b)) = (val["start"].as_str(), val["end"].as_str())
        {
            format!("{a} → {b}")
        } else if r[5] == "multi_select"
            && let Some(items) = val.as_array()
        {
            let labels = items
                .iter()
                .filter_map(|v| v.as_str())
                .map(label)
                .collect::<Vec<_>>();
            if labels
                .iter()
                .any(|s| s.contains(',') || s.starts_with('[') || s.is_empty())
            {
                serde_json::to_string(&labels).unwrap_or_default()
            } else {
                labels.join(", ")
            }
        } else if let Some(s) = val.as_str() {
            label(s)
        } else if let Some(s) = val["start"].as_str().filter(|_| val["end"].is_null()) {
            s.to_owned()
        } else if let Some(a) = val.as_array().filter(|a| a.iter().all(|v| v.is_string())) {
            a.iter()
                .filter_map(|v| v.as_str())
                .map(label)
                .collect::<Vec<_>>()
                .join(", ")
        } else {
            r[4].clone()
        };
        if let Some(row) = m.last_mut() {
            row.push(value)
        }
    })?;
    for (i, field, peer) in mirrors {
        if let Some(name) = column_names.get(&peer).filter(|s| !s.is_empty()) {
            schemas
                .entry(i)
                .or_default()
                .mirrors
                .insert(field, name.clone());
        }
    }
    for (i, name, cfg) in rules {
        if let (Some(via), Some(column)) = (
            cfg["relation"].as_str().and_then(|v| column_names.get(v)),
            cfg["property"].as_str().and_then(|v| column_names.get(v)),
        ) {
            schemas.entry(i).or_default().rollups.insert(
                name,
                crate::relations::Rollup {
                    via: via.clone(),
                    column: column.clone(),
                    op: cfg["function"].as_str().unwrap_or("show_original").into(),
                },
            );
        }
    }
    for (i, m) in matrices {
        data.pages[i].tracker =
            Some(crate::transfer::matrix_tracker(m).map_err(|e| e.to_string())?);
        if let Some(t) = &mut data.pages[i].tracker {
            t.key = format!("{salt}/{}", data.links[i].0);
            t.schema = schemas.remove(&i).unwrap_or_default();
            for (task, key) in t.tasks.iter_mut().zip(keys.remove(&i).unwrap_or_default()) {
                task.key = key;
                for name in t.schema.targets.keys() {
                    if let Some(value) = task.fields.get(name) {
                        task.links.insert(
                            name.clone(),
                            value
                                .split(", ")
                                .filter(|s| !s.is_empty())
                                .map(|s| format!("{salt}/{s}"))
                                .collect(),
                        );
                    }
                }
            }
            t.formulas = formulas.remove(&i).unwrap_or_default();
            t.recalculate();
        }
    }
    Ok(())
}

fn assemble(data: &mut Rows, source: &Path, destination: Option<&Path>) -> Result<(), String> {
    use std::collections::HashMap;
    let titles: HashMap<_, _> = data
        .links
        .iter()
        .zip(&data.pages)
        .map(|((id, _), p)| (id.clone(), p.title.clone()))
        .collect();
    let mut files = HashMap::<String, crate::media::Asset>::new();
    let salt = crate::relations::uid();
    let mut budget = 96usize * 1024 * 1024;
    let base = source.parent().unwrap_or(Path::new("."));
    let mut get_file = |reference: &str| {
        let name = reference.strip_prefix("asset:")?;
        if name.len() != 64 || !name.bytes().all(|b| b.is_ascii_hexdigit()) {
            return None;
        }
        if let Some(a) = files.get(name) {
            return Some(a.clone());
        }
        let dst = destination?;
        let root = base.canonicalize().ok()?;
        let dir = root.join("assets").join(&name[..2]).canonicalize().ok()?;
        if !dir.starts_with(&root) {
            return None;
        }
        for item in std::fs::read_dir(&dir).ok()?.flatten() {
            let p = item.path();
            if p.file_stem()?.to_str() != Some(name) || !item.file_type().ok()?.is_file() {
                continue;
            }
            if !crate::media::supported(
                &p.extension()
                    .unwrap_or_default()
                    .to_string_lossy()
                    .to_ascii_lowercase(),
            ) {
                continue;
            }
            let a = crate::media::Asset::store(&p, dst).ok()?;
            files.insert(name.to_string(), a.clone());
            return Some(a);
        }
        None
    };
    for (i, (id, _)) in data.links.iter().enumerate() {
        let p = &mut data.pages[i];
        if let Some(asset) = get_file(&data.covers[i]).filter(|a| a.image()) {
            p.photo = Some(0);
            p.assets.push(asset)
        }
        let mut lines = vec![];
        let mut stack = vec![(id.as_str(), 0usize, false, 0usize)];
        while let Some((parent, depth, linked, index)) = stack.pop() {
            if depth > 128 {
                return Err("Слишком глубокая вложенность блоков C7".into());
            }
            let Some(node) = data.nodes.get(parent).and_then(|v| v.get(index)) else {
                continue;
            };
            stack.push((parent, depth, linked, index + 1));
            let prop = |key: &str| node.props[key].as_str().unwrap_or_default();
            let mut value = node.text.clone();
            let mut children = node.id.as_str();
            let mut sync = linked;
            let mut next = depth;
            match node.kind.as_str() {
                "image" | "file" => {
                    if let Some(mut file) = get_file(prop("src")) {
                        if !prop("name").is_empty() {
                            file.name = prop("name").into()
                        }
                        p.assets.push(file);
                        value = prop("caption").into()
                    } else {
                        value = format!("! Вложение недоступно · {} {}", prop("name"), prop("src"))
                    }
                }
                "link_to_page" | "linked_view" => {
                    let key = if node.kind == "link_to_page" {
                        "page"
                    } else {
                        "database"
                    };
                    if let Some(title) = titles.get(prop(key)) {
                        value = format!("[[{title}]]")
                    }
                }
                "bookmark" => value = prop("url").into(),
                "table_row" => {
                    if let Some(cells) = node.props["cells"].as_array() {
                        value = format!(
                            "| {} |",
                            cells
                                .iter()
                                .map(|c| c
                                    .as_str()
                                    .unwrap_or_default()
                                    .replace('|', "¦")
                                    .replace('\n', " "))
                                .collect::<Vec<_>>()
                                .join(" | ")
                        );
                    }
                }
                "column_list" => {
                    if let Some(cols) = data.nodes.get(&node.id).filter(|v| {
                        v.len() >= 2
                            && v.len() <= 4
                            && v.iter().all(|c| {
                                data.nodes
                                    .get(&c.id)
                                    .is_some_and(|v| v.len() == 1 && v[0].kind == "paragraph")
                            })
                    }) {
                        value = format!(
                            "::: {}",
                            cols.iter()
                                .map(|c| data.nodes[&c.id][0].text.as_str())
                                .collect::<Vec<_>>()
                                .join(" || ")
                        );
                        children = "";
                    }
                }
                "synced_source" => sync = true,
                "synced_ref" => {
                    sync = true;
                    children = prop("source");
                }
                "toggle" | "toggle_heading_1" | "toggle_heading_2" | "toggle_heading_3" => {
                    next += 1
                }
                _ => {}
            }
            if linked && !value.is_empty() && !value.contains('\n') {
                value = format!("<!--sync:{salt}/{}--> {value}", node.id)
            }
            budget = budget
                .checked_sub(value.len() + depth * 2 + 128)
                .ok_or("Превышен объём импорта")?;
            if !value.is_empty() || node.kind == "paragraph" {
                lines.push(format!("{}{value}", "  ".repeat(depth)))
            }
            if !children.is_empty() && data.nodes.contains_key(children) {
                if stack.len() > 128 {
                    return Err("Цикл вложенности блоков C7".into());
                }
                stack.push((children, next, sync, 0));
            }
        }
        p.text = lines.join("\n");
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    #[test]
    fn c7_discussion() {
        if let Some(seed) = std::env::var_os("SKALDA_RUST_COMMENTS_TEST") {
            let pages = super::read(std::path::Path::new(&seed)).unwrap();
            let page = pages
                .iter()
                .find(|p| p.threads.iter().any(|t| t.quote == "Пример"))
                .unwrap();
            assert!(page.text.contains("**Пример*** текста*"));
            let thread = page.threads.iter().find(|t| t.quote == "Пример").unwrap();
            assert!(thread.resolved);
            assert_eq!(thread.messages.len(), 2);
            assert_eq!(thread.messages[0].author, "Автор");
            assert_eq!(thread.messages[0].body, "Ответ 1");
            assert_eq!(thread.messages[1].body, "Ответ 3");
        }
    }
    #[test]
    fn nested_fixture() {
        let Some(f) = std::env::var_os("SKALDA_RUST_NESTED") else {
            return;
        };
        let dest = std::env::temp_dir()
            .join(crate::relations::uid())
            .join("workspace.json");
        let pages = super::read_into(std::path::Path::new(&f), Some(&dest)).unwrap();
        let page = pages.iter().find(|p| p.title == "Big page").unwrap();
        assert_eq!(page.photo, Some(0));
        assert_eq!(page.assets.len(), 2);
        assert_eq!(
            std::fs::read_dir(dest.parent().unwrap().join("Files"))
                .unwrap()
                .count(),
            1
        );
        assert!(page.text.contains("| Задача | Оценка |\n| Сборка | 10 |"));
        assert!(page.text.contains(">> Группа\n  Вложение"));
        assert!(page.text.contains("$$ x^2 $$"));
        assert!(page.text.contains("\x60\x60\x60javascript\n6 * 7"));
        std::fs::remove_dir_all(dest.parent().unwrap()).unwrap();
    }
    #[test]
    fn seed() {
        if let Some(seed) = std::env::var_os("SKALDA_RUST_SEED") {
            let pages = super::read(std::path::Path::new(&seed)).unwrap();
            let t = pages.iter().find_map(|p| p.tracker.as_ref()).unwrap();
            assert_eq!(t.tasks.len(), 5000);
            for task in &t.tasks {
                assert_eq!(
                    task.fields["Double"].parse::<f64>().unwrap(),
                    task.fields["Points"].parse::<f64>().unwrap() * 2.
                );
            }
            assert!(!t.tasks[0].undated);
            assert!(["High", "Low", "Medium"].contains(&t.tasks[0].fields["Priority"].as_str()));
            println!(
                "{} pages, {} nested",
                pages.len(),
                pages.iter().filter(|p| p.parent.is_some()).count()
            );
            assert!(
                pages
                    .iter()
                    .enumerate()
                    .all(|(i, p)| p.parent.is_none_or(|j| j < i))
            );
            assert!(
                pages
                    .iter()
                    .any(|p| p.title == "Big page" && p.text.lines().count() >= 2000)
            );
        }
    }
}

#[test]
fn c7_database_types_survive_reopen() {
    let mut raw = ptr::null_mut();
    assert_eq!(
        unsafe { sqlite3_open_v2(c":memory:".as_ptr(), &mut raw, 6, ptr::null()) },
        0
    );
    let db = Connection(raw);
    query(db.0, cr#"
        CREATE TABLE pages(id,title,favorite_key,cover);
        CREATE TABLE blocks(id,page_id,type,content,props,parent_id,sort_key,deleted_at);
        CREATE TABLE db_properties(database_id,id,name,type,config,sort_key);
        CREATE TABLE db_values(page_id,property_id,value);
        INSERT INTO pages VALUES('a','База',NULL,NULL),('b','Строка',NULL,NULL);
        INSERT INTO blocks VALUES('a',NULL,'database',NULL,NULL,NULL,0,NULL),('b','a','page',NULL,NULL,NULL,1,NULL);
        INSERT INTO db_properties VALUES
        ('a','title','Name','title','{}',0),
        ('a','code','Код','text','{}',1),
        ('a','tags','Метки','multi_select','{"options":[{"id":"x","name":"А, Б"},{"id":"y","name":"Тест"}]}',2),
        ('a','dates','Период','date','{}',3),
        ('a','expr','Итог','formula','{"expression":"prop(\"Name\") + prop(\"Код\") + prop(\"Метки\").first() + prop(\"Период\").end().formatDate(\"DD.MM\")"}',4);
        INSERT INTO db_values VALUES ('b','code','[{"t":"00"},{"t":"3","marks":{"b":true}}]'),
        ('b','tags','["x","y"]'),('b','dates','{"start":"2024-02-01","end":"2024-02-29"}');
    "#,|_|{}).unwrap();
    let pages = read_connection(db.0, Path::new("memory.db"), None).unwrap();
    let tracker = pages.iter().find_map(|p| p.tracker.as_ref()).unwrap();
    assert_eq!(tracker.tasks[0].fields["Итог"], "Строка003А, Б29.02");
    let mut reopened: crate::tasks::Tracker =
        serde_json::from_slice(&serde_json::to_vec(tracker).unwrap()).unwrap();
    reopened.tasks[0].name = "Задача".into();
    reopened.recalculate();
    assert_eq!(reopened.tasks[0].fields["Итог"], "Задача003А, Б29.02");
}
