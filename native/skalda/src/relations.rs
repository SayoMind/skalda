use crate::{
    model::Page,
    skin::*,
    tasks::{STAGES, Task, Tracker},
};
use eframe::egui::*;
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, HashMap, HashSet};

pub fn uid() -> String {
    static NEXT: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(1);
    format!(
        "{:x}-{:x}",
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .unwrap_or_default()
            .as_nanos(),
        NEXT.fetch_add(1, std::sync::atomic::Ordering::Relaxed)
    )
}
#[derive(Clone, Serialize, Deserialize)]
pub struct Rollup {
    pub via: String,
    pub column: String,
    pub op: String,
}
#[derive(Default, Clone, Serialize, Deserialize)]
pub struct Schema {
    #[serde(default, skip_serializing_if = "BTreeMap::is_empty")]
    pub property_types: BTreeMap<String, String>,
    #[serde(default)]
    pub mirrors: BTreeMap<String, String>,
    pub targets: BTreeMap<String, String>,
    pub rollups: BTreeMap<String, Rollup>,
}
#[derive(Default, Clone)]
pub struct Draft {
    pub expanded: bool,
    pub mirror: bool,
    db: String,
    via: String,
    column: String,
    op: usize,
}
const OPS: [(&str, &str); 22] = [
    ("count_all", "Количество"),
    ("sum", "Сумма"),
    ("average", "Среднее"),
    ("min", "Минимум"),
    ("max", "Максимум"),
    ("median", "Медиана"),
    ("range", "Размах"),
    ("show_original", "Все значения"),
    ("show_unique", "Уникальные"),
    ("count_values", "Число значений"),
    ("count_unique", "Число уникальных"),
    ("count_empty", "Пусто"),
    ("count_not_empty", "Заполнено"),
    ("percent_empty", "Доля пустых"),
    ("percent_not_empty", "Доля заполненных"),
    ("checked", "Отмечено"),
    ("unchecked", "Не отмечено"),
    ("percent_checked", "Доля отмеченных"),
    ("percent_unchecked", "Доля без отметки"),
    ("earliest", "Первая дата"),
    ("latest", "Последняя дата"),
    ("date_range", "Дней между датами"),
];
pub fn aggregate(op: &str, values: Vec<String>) -> String {
    let n = values.len();
    let mut unique = HashSet::new();
    let flat: Vec<_> = values
        .iter()
        .map(|s| s.trim())
        .filter(|s| !s.is_empty())
        .collect();
    let distinct: Vec<_> = flat.iter().copied().filter(|s| unique.insert(*s)).collect();
    let ratio = |count: usize| {
        if n == 0 {
            String::new()
        } else {
            (count as f64 / n as f64).to_string()
        }
    };
    let checked = flat
        .iter()
        .filter(|&&v| matches!(v, "true" | "Да" | "Готово"))
        .count();
    match op {
        "show_original" => flat.join(", "),
        "show_unique" => distinct.join(", "),
        "count_all" => n.to_string(),
        "count_values" | "count_not_empty" => flat.len().to_string(),
        "count_unique" => distinct.len().to_string(),
        "count_empty" => (n - flat.len()).to_string(),
        "percent_empty" => ratio(n - flat.len()),
        "percent_not_empty" => ratio(flat.len()),
        "checked" => checked.to_string(),
        "unchecked" => (n - checked).to_string(),
        "percent_checked" => ratio(checked),
        "percent_unchecked" => ratio(n - checked),
        "earliest" | "latest" | "date_range" => {
            let mut days: Vec<_> = flat
                .iter()
                .filter_map(|s| s.parse::<chrono::NaiveDate>().ok())
                .collect();
            days.sort_unstable();
            if let (Some(a), Some(b)) = (days.first(), days.last()) {
                match op {
                    "earliest" => a.to_string(),
                    "latest" => b.to_string(),
                    _ => (*b - *a).num_days().to_string(),
                }
            } else {
                String::new()
            }
        }
        _ => {
            let mut v: Vec<_> = flat
                .iter()
                .filter_map(|s| s.replace(',', ".").parse::<f64>().ok())
                .filter(|v| v.is_finite())
                .collect();
            if op == "sum" {
                return v.iter().fold(0.0, |sum, n| sum + n).to_string();
            }
            if v.is_empty() {
                return String::new();
            }
            v.sort_by(f64::total_cmp);
            let m = v.len();
            match op {
                "min" => v[0],
                "max" => v[m - 1],
                "median" => (v[m / 2] + v[(m - 1) / 2]) / 2.,
                "range" => v[m - 1] - v[0],
                "average" => v.iter().sum::<f64>() / m as f64,
                _ => return "#Ошибка".into(),
            }
            .to_string()
        }
    }
}
pub fn value(t: &Task, name: &str) -> String {
    match name {
        "Название" => t.name.clone(),
        "Статус" => STAGES[t.stage].into(),
        "Срок" if !t.undated => t.date.to_string(),
        _ => t.fields.get(name).cloned().unwrap_or_default(),
    }
}
/// Reconcile the reverse side only after an edit to the authoritative tracker.
/// An empty peer name is a one-shot request to create a new reverse column.
pub fn edited(pages: &mut [Page], i: usize) {
    let title = pages[i].name().to_owned();
    if let Some(mut src) = pages[i].tracker.take() {
        for (field, peer) in &mut src.schema.mirrors {
            let Some(target) = src.schema.targets.get(field) else {
                continue;
            };
            let Some(dst) = pages
                .iter_mut()
                .filter(|p| !p.deleted)
                .filter_map(|p| p.tracker.as_mut())
                .find(|t| &t.key == target)
            else {
                continue;
            };
            if peer.is_empty() {
                let base = format!("{title} · {field}");
                *peer = base.clone();
                let mut n = 2;
                while dst.fields.contains(peer) {
                    *peer = format!("{base} ({n})");
                    n += 1;
                }
                dst.fields.push(peer.clone());
                dst.schema.targets.insert(peer.clone(), src.key.clone());
                dst.schema.mirrors.insert(peer.clone(), field.clone());
            }
            if dst.schema.targets.get(peer) != Some(&src.key)
                || dst.schema.mirrors.get(peer) != Some(field)
            {
                continue;
            }
            let mut backlinks: HashMap<&str, Vec<String>> = HashMap::new();
            for row in &src.tasks {
                for key in row.links.get(field).into_iter().flatten() {
                    let links = backlinks.entry(key).or_default();
                    if links.last() != Some(&row.key) {
                        links.push(row.key.clone())
                    }
                }
            }
            for row in &mut dst.tasks {
                if let Some(links) = backlinks.remove(row.key.as_str()) {
                    row.links.insert(peer.clone(), links);
                } else {
                    row.links.remove(peer);
                }
            }
        }
        pages[i].tracker = Some(src);
    }
    refresh(pages);
}

pub fn refresh(pages: &mut [Page]) {
    let mut todo: Vec<_> = pages
        .iter()
        .enumerate()
        .filter_map(|(i, p)| {
            p.tracker
                .as_ref()
                .filter(|t| !t.schema.targets.is_empty())
                .map(|_| i)
        })
        .collect();
    if todo.is_empty() {
        return;
    }
    let mut waiting: HashSet<_> = todo
        .iter()
        .map(|&i| pages[i].tracker.as_ref().unwrap().key.clone())
        .collect();
    while !todo.is_empty() {
        let pos = todo
            .iter()
            .position(|&i| {
                pages[i]
                    .tracker
                    .as_ref()
                    .unwrap()
                    .schema
                    .targets
                    .values()
                    .all(|k| !waiting.contains(k))
            })
            .unwrap_or(0);
        let i = todo.swap_remove(pos);
        let mut tr = pages[i].tracker.take().unwrap();
        waiting.remove(&tr.key);
        for (field, key) in &tr.schema.targets {
            let snapshot = (&tr.key == key).then(|| tr.clone());
            let target = pages
                .iter()
                .filter(|p| !p.deleted)
                .filter_map(|p| p.tracker.as_ref())
                .find(|t| &t.key == key)
                .or(snapshot.as_ref());
            let rows: HashMap<_, _> = target
                .into_iter()
                .flat_map(|t| &t.tasks)
                .map(|t| (t.key.as_str(), t))
                .collect();
            for t in &mut tr.tasks {
                let mut seen = HashSet::new();
                let linked: Vec<_> = t
                    .links
                    .get(field)
                    .into_iter()
                    .flatten()
                    .filter(|k| seen.insert(*k))
                    .filter_map(|k| rows.get(k.as_str()).copied())
                    .collect();
                t.fields.insert(
                    field.clone(),
                    linked
                        .iter()
                        .map(|r| r.name.as_str())
                        .collect::<Vec<_>>()
                        .join(", "),
                );
                for (col, rule) in &tr.schema.rollups {
                    if &rule.via == field {
                        let result = aggregate(
                            &rule.op,
                            linked.iter().map(|r| value(r, &rule.column)).collect(),
                        );
                        t.fields.insert(col.clone(), result);
                    }
                }
            }
        }
        tr.recalculate();
        pages[i].tracker = Some(tr);
    }
}
pub fn controls(ui: &mut Ui, s: Skin) {
    ui.spacing_mut().interact_size.y = 32.;
    ui.spacing_mut().item_spacing.y = 6.;
    let v = ui.visuals_mut();
    v.widgets.inactive.bg_stroke = Stroke::NONE;
    v.widgets.inactive.weak_bg_fill = s.well;
    v.widgets.inactive.bg_fill = s.well;
    v.widgets.inactive.corner_radius = 8.into();
    v.widgets.hovered.bg_stroke = Stroke::NONE;
    v.widgets.hovered.weak_bg_fill = s.active;
    v.widgets.hovered.corner_radius = 8.into();
    v.widgets.active.bg_stroke = Stroke::NONE;
    v.widgets.active.weak_bg_fill = s.active;
    v.widgets.active.corner_radius = 8.into();
}
fn command(ui: &mut Ui, s: Skin, title: &str, enabled: bool) -> bool {
    let b = ui.allocate_space(vec2(156., 32.)).1;
    if enabled {
        return s.button(ui, b, title, title, true);
    }
    ui.painter().rect_filled(b, crate::skin::R_CONTROL, s.well);
    ui.painter().text(
        b.center(),
        Align2::CENTER_CENTER,
        crate::locale::tr(title),
        FontId::proportional(13.),
        s.muted,
    );
    false
}
pub struct Catalog<'a>(pub &'a [Page], pub &'a [Page]);
impl Catalog<'_> {
    fn iter(&self) -> impl Iterator<Item = (&str, &Tracker)> {
        self.0
            .iter()
            .chain(self.1)
            .filter(|p| !p.deleted)
            .filter_map(|p| p.tracker.as_ref().map(|t| (p.name(), t)))
    }
    pub fn picker(&self, ui: &mut Ui, s: Skin, task: &mut Task, field: &str, target: &str) {
        let Some((_, db)) = self.iter().find(|(_, d)| d.key == target) else {
            ui.label(crate::locale::tr("База недоступна"));
            return;
        };
        controls(ui, s);
        let links = task.links.entry(field.into()).or_default();
        ComboBox::from_id_salt(("links", field))
            .width(220.)
            .selected_text(if links.is_empty() {
                "Выбрать записи".into()
            } else {
                format!("Связано · {}", links.len())
            })
            .show_ui(ui, |ui| {
                ScrollArea::vertical().max_height(207.).show_rows(
                    ui,
                    26.,
                    db.tasks.len(),
                    |ui, range| {
                        for row in &db.tasks[range] {
                            let mut on = links.contains(&row.key);
                            if ui
                                .add_sized(
                                    [210., 26.],
                                    Checkbox::new(
                                        &mut on,
                                        row.name.chars().take(24).collect::<String>(),
                                    ),
                                )
                                .changed()
                            {
                                if on {
                                    links.push(row.key.clone())
                                } else {
                                    links.retain(|v| v != &row.key)
                                }
                            }
                        }
                    },
                );
            });
    }
    pub fn options(&self, ui: &mut Ui, s: Skin, tr: &mut Tracker, name: &str) -> bool {
        let d = &mut tr.relation_draft;
        if !self.iter().any(|_| true) {
            return false;
        }
        let was_expanded = d.expanded;
        if crate::journal::action(ui, s, "Связи и сводные значения", d.expanded)
        {
            d.expanded ^= true
        }
        if !d.expanded {
            return false;
        }
        controls(ui, s);
        ui.add_space(6.);
        ui.label(crate::locale::tr(
            "Введите название нового свойства в поле выше.",
        ));
        let usable = !name.is_empty()
            && !tr.fields.iter().any(|x| x == name)
            && !["Название", "Статус", "Срок", "id"].contains(&name);
        let mut added = false;
        s.check(
            ui,
            &mut d.mirror,
            crate::locale::tr("Создать обратное поле в связанной базе"),
            false,
        );

        ui.horizontal(|ui| {
            let current = self
                .iter()
                .find(|(_, t)| t.key == d.db)
                .map_or("Выберите базу", |(n, _)| n);
            ComboBox::from_id_salt("db")
                .selected_text(current)
                .width(206.)
                .show_ui(ui, |ui| {
                    for (n, t) in self.iter() {
                        ui.selectable_value(&mut d.db, t.key.clone(), n);
                    }
                });
            if command(ui, s, "Добавить связь", usable && !d.db.is_empty()) {
                if d.mirror {
                    tr.schema.mirrors.insert(name.into(), String::new());
                }
                tr.schema.targets.insert(name.into(), d.db.clone());
                tr.fields.push(name.into());
                added = true
            }
        });
        if !tr.schema.targets.is_empty() {
            ui.horizontal_wrapped(|ui| {
                ComboBox::from_id_salt("via")
                    .selected_text(if d.via.is_empty() {
                        "Связь"
                    } else {
                        &d.via
                    })
                    .show_ui(ui, |ui| {
                        for field in tr.schema.targets.keys() {
                            if ui
                                .selectable_value(&mut d.via, field.clone(), field)
                                .changed()
                            {
                                d.column.clear()
                            }
                        }
                    });
                if let Some((_, t)) = self
                    .iter()
                    .find(|(_, t)| tr.schema.targets.get(&d.via) == Some(&t.key))
                {
                    ComboBox::from_id_salt("col")
                        .selected_text(if d.column.is_empty() {
                            "Свойство"
                        } else {
                            &d.column
                        })
                        .show_ui(ui, |ui| {
                            for col in ["Название", "Статус", "Срок"]
                                .into_iter()
                                .chain(t.fields.iter().map(String::as_str))
                            {
                                ui.selectable_value(&mut d.column, col.into(), col);
                            }
                        });
                    ComboBox::from_id_salt("op")
                        .selected_text(OPS[d.op].1)
                        .show_ui(ui, |ui| {
                            for (i, (_, label)) in OPS.iter().enumerate() {
                                ui.selectable_value(&mut d.op, i, *label);
                            }
                        });
                    if command(
                        ui,
                        s,
                        "Добавить сводку",
                        usable && !added && !d.column.is_empty(),
                    ) {
                        tr.schema.rollups.insert(
                            name.into(),
                            Rollup {
                                via: d.via.clone(),
                                column: d.column.clone(),
                                op: OPS[d.op].0.into(),
                            },
                        );
                        tr.fields.push(name.into());
                        added = true
                    }
                }
            });
        }
        if !was_expanded {
            ui.scroll_to_cursor(Some(Align::BOTTOM));
        }
        added
    }
}
#[cfg(test)]
mod tests {
    #[test]
    fn edit_both_sides() {
        let mut a = Tracker::new(true);
        let b = Tracker::new(true);
        a.schema.targets.insert("Работы".into(), b.key.clone());
        a.schema.mirrors.insert("Работы".into(), String::new());
        a.tasks[1]
            .links
            .insert("Работы".into(), vec![b.tasks[2].key.clone()]);
        let mut pages = vec![
            Page {
                title: "Проект".into(),
                tracker: Some(a),
                ..Default::default()
            },
            Page {
                tracker: Some(b),
                ..Default::default()
            },
        ];
        edited(&mut pages, 0);
        let peer = "Проект · Работы";
        let key = pages[0].tracker.as_ref().unwrap().tasks[1].key.clone();
        let other = pages[1].tracker.as_mut().unwrap();
        assert_eq!(other.tasks[2].links[peer], vec![key.clone()]);
        other.tasks[2].links.remove(peer);
        other.tasks[3].links.insert(peer.into(), vec![key]);
        let moved = other.tasks[3].key.clone();
        edited(&mut pages, 1);
        let a = pages[0].tracker.as_mut().unwrap();
        assert_eq!(a.tasks[1].links["Работы"], vec![moved]);
        a.tasks.remove(1);
        edited(&mut pages, 0);
        let b = pages[1].tracker.as_ref().unwrap();
        assert!(!b.tasks[3].links.contains_key(peer));
        assert_eq!(b.fields.len(), 1);
    }

    use super::*;
    #[test]
    fn edit_and_reload() {
        let mut db = Tracker::new(true);
        let mut source = Tracker::new(true);
        let row = &mut db.tasks[1];
        row.fields.insert("Часы".into(), "17".into());
        source
            .schema
            .targets
            .insert("Проект".into(), db.key.clone());
        source.schema.rollups.insert(
            "Итого".into(),
            Rollup {
                via: "Проект".into(),
                column: "Часы".into(),
                op: "sum".into(),
            },
        );
        source.tasks[0]
            .links
            .insert("Проект".into(), vec![row.key.clone(), row.key.clone()]);
        let mut pages = [db, source].map(|t| Page {
            tracker: Some(t),
            ..Default::default()
        });
        refresh(&mut pages);
        let mut pages: Vec<Page> =
            serde_json::from_slice(&serde_json::to_vec(&pages).unwrap()).unwrap();
        pages[0].tracker.as_mut().unwrap().tasks[1].name = "Отчёт".into();
        refresh(&mut pages);
        let fields = &pages[1].tracker.as_ref().unwrap().tasks[0].fields;
        assert_eq!(fields["Проект"], "Отчёт");
        assert_eq!(fields["Итого"], "17");
        pages[0].tracker.as_mut().unwrap().tasks.remove(1);
        refresh(&mut pages);
        assert_eq!(
            pages[1].tracker.as_ref().unwrap().tasks[0].fields["Итого"],
            "0"
        );
    }
    #[test]
    fn aggregates() {
        let data = || ["2", "4", "", "2"].map(String::from).to_vec();
        for (op, expected) in [
            ("count_all", "4"),
            ("sum", "8"),
            ("median", "2"),
            ("range", "2"),
            ("count_unique", "2"),
            ("percent_empty", "0.25"),
        ] {
            assert_eq!(aggregate(op, data()), expected)
        }
        assert_eq!(
            aggregate("date_range", vec!["2026-12-31".into(), "2027-01-03".into()]),
            "3"
        )
    }
}
