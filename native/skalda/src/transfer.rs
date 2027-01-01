use crate::{
    model::Page,
    tasks::{STAGES, Task, Tracker},
};
use chrono::{Local, NaiveDate};
use serde_json::{Value, json};
use std::{
    collections::BTreeMap,
    fs,
    io::{Read, Write},
    path::Path,
};
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
const LIMIT: u64 = 64 * 1024 * 1024;
type Matrix = Vec<Vec<String>>;
fn text(v: &Value) -> String {
    match v {
        Value::String(s) => s.clone(),
        Value::Null => String::new(),
        _ => v.to_string(),
    }
}
fn from_json(v: Value) -> Result<Matrix> {
    let package = v["format"] == "skalda-db-export";
    let root = if package { &v["database"] } else { &v };
    let rows = root
        .as_array()
        .or_else(|| root["rows"].as_array())
        .ok_or("В файле нет строк")?;
    let mut cols = vec![];
    for p in root["properties"].as_array().into_iter().flatten() {
        cols.push((text(&p["name"]), text(&p["id"]), text(&p["type"])));
    }
    if cols.is_empty() {
        for row in rows {
            if let Some(obj) = row.as_object() {
                for k in obj.keys() {
                    if !cols.iter().any(|(name, _, _)| name == k) {
                        cols.push((k.clone(), k.clone(), String::new()))
                    }
                }
            }
        }
    }
    let mut out = vec![
        cols.iter()
            .map(|(name, _, kind)| {
                if kind == "title" {
                    "Название".into()
                } else {
                    name.clone()
                }
            })
            .collect(),
    ];
    for row in rows {
        let values = cols
            .iter()
            .map(|(name, id, kind)| {
                if !package {
                    return text(&row[name]);
                }
                if kind == "title" {
                    return text(&row["title"]);
                }
                let cell = &row["cells"][id];
                text(cell.get("display").unwrap_or(cell))
            })
            .collect();
        out.push(values);
    }
    Ok(out)
}
fn csv_rows(data: &[u8]) -> Result<Matrix> {
    let first = data.split(|b| *b == 10).next().unwrap_or_default();
    let delimiter = (*b",;\t")
        .into_iter()
        .max_by_key(|ch| first.iter().filter(|v| *v == ch).count())
        .unwrap();
    let mut reader = csv::ReaderBuilder::new()
        .delimiter(delimiter)
        .has_headers(false)
        .from_reader(data);
    Ok(reader
        .records()
        .map(|r| r.map(|r| r.iter().map(str::to_owned).collect()))
        .collect::<std::result::Result<_, _>>()?)
}
fn rows(path: &Path) -> Result<Matrix> {
    let ext = path
        .extension()
        .and_then(|s| s.to_str())
        .unwrap_or_default()
        .to_lowercase();
    if fs::metadata(path)?.len() > LIMIT {
        return Err("Файл больше 64 МиБ".into());
    }
    if ext == "xlsx" {
        use calamine::Reader;
        let mut book = calamine::open_workbook_auto(path)?;
        let first = book.worksheet_range_at(0).ok_or("Нет листа Excel")??;
        return Ok(first
            .rows()
            .map(|r| r.iter().map(ToString::to_string).collect())
            .collect());
    }
    let (raw, json) = if ext == "zip" {
        let mut z = zip::ZipArchive::new(fs::File::open(path)?)?;
        let name = z
            .file_names()
            .find(|f| *f == "database.json")
            .or_else(|| z.file_names().find(|f| f.ends_with("_all.csv")))
            .or_else(|| z.file_names().find(|f| f.ends_with(".csv")))
            .ok_or("В ZIP нет database.json или CSV")?
            .to_owned();
        let mut data = vec![];
        z.by_name(&name)?.take(LIMIT + 1).read_to_end(&mut data)?;
        if data.len() as u64 > LIMIT {
            return Err("Таблица больше 64 МиБ".into());
        }
        (data, name.ends_with(".json"))
    } else {
        (fs::read(path)?, ext == "json")
    };
    let bytes = raw.strip_prefix(&[239, 187, 191]).unwrap_or(&raw);
    if json {
        from_json(serde_json::from_slice(bytes)?)
    } else {
        csv_rows(bytes)
    }
}
pub fn import(path: &Path) -> Result<Vec<Page>> {
    let matrix = rows(path)?;
    let tracker = matrix_tracker(matrix)?;
    Ok(vec![Page {
        title: path
            .file_stem()
            .unwrap_or_default()
            .to_string_lossy()
            .to_string(),
        tracker: Some(tracker),
        ..Default::default()
    }])
}
pub fn matrix_tracker(matrix: Matrix) -> Result<Tracker> {
    let headers = matrix.first().ok_or("Пустая таблица")?;
    if headers.is_empty() || headers.len() > 256 || matrix.len() > 100_001 {
        return Err("Поддерживаются до 256 столбцов и 100 000 строк".into());
    }
    let col = |names: &[&str]| {
        headers
            .iter()
            .position(|v| names.contains(&v.trim().to_lowercase().as_str()))
    };
    let title = col(&["name", "title", "название", "имя", "задача"]).unwrap_or(0);
    let stage = col(&["stage", "status", "статус", "этап"]);
    let date = col(&["date", "due", "срок", "дата"]);
    let mut tracker = Tracker::new(false);
    let mut extra = BTreeMap::new();
    for (i, key) in headers.iter().enumerate() {
        if i == title || Some(i) == stage || Some(i) == date {
            continue;
        }
        let mut label = key.clone();
        if label.is_empty() {
            label = format!("Столбец {}", i + 1)
        }
        while tracker.fields.contains(&label) {
            label.push('_')
        }
        extra.insert(i, label.clone());
        tracker.fields.push(label);
    }
    for row in matrix.iter().skip(1) {
        let get = |idx: usize| row.get(idx).map(String::as_str).unwrap_or_default();
        let status = stage.map(get).unwrap_or_default();
        let deadline = date.map(get).unwrap_or_default();
        let mut fields: BTreeMap<_, _> = extra
            .iter()
            .map(|(i, k)| (k.clone(), get(*i).to_string()))
            .collect();
        let stage = match status.to_lowercase().as_str() {
            "done" | "готово" | "завершено" => 2,
            "doing" | "в работе" | "in progress" => 1,
            "" | "запланировано" | "todo" => 0,
            _ => {
                fields.insert("Исходный статус".into(), status.into());
                0
            }
        };
        let day = NaiveDate::parse_from_str(deadline, "%Y-%m-%d")
            .or_else(|_| NaiveDate::parse_from_str(deadline, "%d.%m.%Y"))
            .ok();
        if day.is_none() && !deadline.is_empty() {
            fields.insert("Исходный срок".into(), deadline.into());
        }
        for k in fields.keys() {
            if !tracker.fields.contains(k) {
                tracker.fields.push(k.clone());
            }
        }
        tracker.tasks.push(Task {
            key: crate::relations::uid(),
            links: Default::default(),
            name: get(title).to_owned(),
            stage,
            date: day.unwrap_or_else(|| Local::now().date_naive()),
            fields,
            undated: day.is_none(),
        });
    }
    Ok(tracker)
}
fn safe_cell(s: &str) -> String {
    if s.trim_start().starts_with(['=', '+', '-', '@']) && s.parse::<f64>().is_err() {
        format!("'{s}")
    } else {
        s.to_owned()
    }
}
pub fn export(page: &Page, dir: &Path, ext: &str) -> Result<String> {
    fs::create_dir_all(dir)?;
    let path = dir.join(format!(
        "Skalda-{}.{}",
        Local::now().format("%Y%m%d-%H%M%S-%3f"),
        ext
    ));
    let mut raw = vec![];
    if ext == "md" {
        raw = format!(
            "# {}\n\n{}",
            page.name(),
            page.tracker
                .as_ref()
                .map(Tracker::markdown)
                .unwrap_or_else(|| page.text.clone())
        )
        .into_bytes()
    } else {
        let t = page.tracker.as_ref().ok_or("Нужна таблица")?;
        let mut header = vec!["Название".to_string(), "Статус".into(), "Срок".into()];
        header.extend(t.fields.iter().cloned());
        let mut rows: Matrix = vec![];
        for task in &t.tasks {
            let mut row = vec![
                task.name.clone(),
                STAGES[task.stage].into(),
                if task.undated {
                    String::new()
                } else {
                    task.date.to_string()
                },
            ];
            row.extend(
                t.fields
                    .iter()
                    .map(|k| task.fields.get(k).cloned().unwrap_or_default()),
            );
            rows.push(row);
        }
        match ext {
            "csv" => {
                raw.extend([239, 187, 191]);
                let mut writer = csv::Writer::from_writer(&mut raw);
                for row in std::iter::once(&header).chain(&rows) {
                    writer.write_record(row.iter().map(|s| safe_cell(s)))?
                }
                writer.flush()?
            }
            "xlsx" => {
                let mut book = rust_xlsxwriter::Workbook::new();
                let ws = book.add_worksheet();
                for (i, row) in std::iter::once(&header).chain(&rows).enumerate() {
                    for (j, s) in row.iter().enumerate() {
                        ws.write_string(i as u32, j as u16, s)?;
                    }
                }
                ws.autofit();
                raw = book.save_to_buffer()?
            }
            "json" | "skaldadb.zip" => {
                let package = ext.ends_with("zip");
                let properties:Vec<_>=header.iter().enumerate().map(|(i,name)|json!({"id":format!("p{i}"),"name":name,"type":match i{0=>"title",2=>"date",_=>"text"},"config":{},"sortKey":format!("{i:04}")})).collect();
                let entries: Vec<_> = rows
                    .iter()
                    .enumerate()
                    .map(|(n, row)| {
                        let mut value = json!({"id":format!("r{n}")});
                        if package {
                            value["title"] = json!(row[0]);
                            value["cells"] = json!({});
                            value["blocks"] = json!([]);
                        }
                        for (j, key) in header.iter().enumerate() {
                            if package {
                                if j > 0 {
                                    value["cells"][format!("p{j}")] =
                                        json!({"raw":row[j],"display":row[j]});
                                }
                            } else {
                                value[key] = json!(row[j]);
                            }
                        }
                        value
                    })
                    .collect();
                let db = json!({"title":page.name(),"id":"db","properties":properties,"rows":entries,"views":[],"templates":[]});
                if package {
                    let mut z = zip::ZipWriter::new(std::io::Cursor::new(&mut raw));
                    z.start_file("database.json", zip::write::SimpleFileOptions::default())?;
                    serde_json::to_writer(
                        &mut z,
                        &json!({"format":"skalda-db-export","version":1,"database":db}),
                    )?;
                    z.finish()?;
                } else {
                    let mut doc = db;
                    doc["format"] = json!("skalda-db-json");
                    doc["version"] = json!(1);
                    raw = serde_json::to_vec_pretty(&doc)?
                }
            }
            _ => return Err("Неизвестный формат".into()),
        }
    }
    let mut file = fs::File::create_new(&path)?;
    file.write_all(&raw)?;
    file.sync_all()?;
    Ok(path.display().to_string())
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn unknown_values() {
        let t =
            matrix_tracker(csv_rows("Name,Status,Due\nА,Пауза,\nБ,Done,позже".as_bytes()).unwrap())
                .unwrap();
        assert!(t.tasks[0].undated);
        assert_eq!(t.tasks[0].fields["Исходный статус"], "Пауза");
        assert_eq!(t.tasks[1].fields["Исходный срок"], "позже");
        assert_eq!(t.tasks[1].stage, 2);
    }
    #[test]
    fn exchange() {
        let dir = std::env::temp_dir().join(format!("skalda-transfer-{}", std::process::id()));
        let p = Page {
            title: "Пример".into(),
            tracker: Some(Tracker::new(true)),
            ..Default::default()
        };
        for format in ["csv", "json", "skaldadb.zip", "xlsx"] {
            let name = export(&p, &dir, format).unwrap();
            let page = import(Path::new(&name)).unwrap().remove(0);
            assert_eq!(
                page.tracker.unwrap().markdown(),
                p.tracker.as_ref().unwrap().markdown()
            );
            fs::remove_file(name).unwrap();
        }
        fs::remove_dir(dir).unwrap();
    }
}
