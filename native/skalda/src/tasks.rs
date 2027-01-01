use crate::skin::*;
use chrono::{Datelike, Days, Local, Months, NaiveDate};
use eframe::egui::*;
use serde::{Deserialize, Serialize};

#[derive(Clone, Serialize, Deserialize)]
pub struct Task {
    #[serde(default = "crate::relations::uid")]
    pub key: String,
    #[serde(default)]
    pub links: std::collections::BTreeMap<String, Vec<String>>,
    #[serde(default)]
    pub fields: std::collections::BTreeMap<String, String>,
    #[serde(default)]
    pub undated: bool,
    pub name: String,
    pub stage: usize,
    pub date: NaiveDate,
}
#[derive(Clone, Serialize, Deserialize)]
pub struct Tracker {
    #[serde(default = "crate::relations::uid")]
    pub key: String,
    #[serde(default)]
    pub schema: crate::relations::Schema,
    #[serde(skip)]
    pub relation_draft: crate::relations::Draft,
    pub tasks: Vec<Task>,
    #[serde(default)]
    pub fields: Vec<String>,
    #[serde(default)]
    filter: usize,
    #[serde(default)]
    order: usize,
    #[serde(skip)]
    pub options: bool,
    #[serde(default)]
    pub group: String,
    #[serde(skip)]
    collapsed: std::collections::BTreeSet<String>,
    #[serde(skip)]
    new_field: String,
    #[serde(skip)]
    expression: String,
    #[serde(default)]
    pub formulas: std::collections::BTreeMap<String, String>,
    pub view: usize,
    month: NaiveDate,
    #[serde(skip)]
    query: String,
    #[serde(skip)]
    editing: Option<(Option<usize>, Task)>,
}
pub const STAGES: [&str; 3] = ["Запланировано", "В работе", "Готово"];
const MONTHS: [&str; 12] = [
    "Январь",
    "Февраль",
    "Март",
    "Апрель",
    "Май",
    "Июнь",
    "Июль",
    "Август",
    "Сентябрь",
    "Октябрь",
    "Ноябрь",
    "Декабрь",
];
impl Tracker {
    pub fn new(sample: bool) -> Self {
        let today = Local::now().date_naive();
        let month = today.with_day(1).unwrap();
        let tasks = if sample {
            [
                ("Собрать идеи", 2, 3),
                ("Подготовить черновик", 1, 7),
                ("Уточнить сроки", 1, 11),
                ("Запланировать встречу", 0, 15),
                ("Обновить материалы", 0, 19),
                ("Подвести итоги", 0, 26),
            ]
            .into_iter()
            .map(|(name, stage, d)| Task {
                key: crate::relations::uid(),
                links: Default::default(),
                name: name.into(),
                fields: Default::default(),
                undated: false,
                stage,
                date: month.with_day(d).unwrap(),
            })
            .collect()
        } else {
            vec![]
        };
        Self {
            key: crate::relations::uid(),
            schema: Default::default(),
            relation_draft: Default::default(),
            tasks,
            fields: vec![],
            filter: 0,
            order: 0,
            options: false,
            group: String::new(),
            collapsed: Default::default(),
            new_field: String::new(),
            expression: String::new(),
            formulas: Default::default(),
            view: 0,
            month,
            query: String::new(),
            editing: None,
        }
    }
    pub fn recalculate(&mut self) {
        for t in &mut self.tasks {
            crate::formula::update(&self.formulas, &mut t.fields);
        }
    }
    pub fn valid(&self) -> bool {
        self.view < 6
            && self.filter <= 3
            && self.order <= 3
            && self.tasks.iter().all(|t| t.stage < 3)
            && self.month.day() == 1
    }
    pub fn markdown(&self) -> String {
        self.tasks
            .iter()
            .map(|t| {
                format!(
                    "- [{}] {} · {} · {}\n",
                    if t.stage == 2 { "x" } else { " " },
                    t.name,
                    STAGES[t.stage],
                    if t.undated {
                        String::from("Без срока")
                    } else {
                        t.date.to_string()
                    }
                )
            })
            .collect()
    }
    pub fn inspect(&mut self, i: usize) {
        self.editing = Some((Some(i), self.tasks[i].clone()))
    }
    pub fn add(&mut self, day: NaiveDate) {
        self.editing = Some((
            None,
            Task {
                key: crate::relations::uid(),
                links: Default::default(),
                name: String::new(),
                fields: Default::default(),
                undated: false,
                stage: 0,
                date: day,
            },
        ));
    }
    pub fn show(&mut self, ui: &mut Ui, s: Skin, catalog: &crate::relations::Catalog) -> bool {
        let mut changed = false;
        let room = ui.available_width();
        let pos = ui.next_widget_position();
        let x = pos.x;
        let y = pos.y;
        let labels = [
            "Таблица",
            "Доска",
            "Календарь",
            "Галерея",
            "Список",
            "Таймлайн",
        ];
        let step = ((room - 6.) / 6.).min(95.);
        let width = step * 6. + 6.;
        ui.painter().rect_filled(r(x, y, width, 36.), 9, s.well);
        for (i, label) in labels.iter().enumerate() {
            if s.button(
                ui,
                r(x + 3. + step * i as f32, y + 3., step, 30.),
                label,
                label,
                self.view == i,
            ) {
                self.view = i;
                changed = true
            }
        }
        let y = if room - width < 345. { y + 44. } else { y };
        let size = if y > pos.y {
            (room - 222.).min(255.)
        } else {
            (room - width - 227.).min(205.)
        };
        let search = r(x + room - size - 221., y, size, 36.);
        ui.painter().rect_filled(search, 8, s.well);
        ui.place(
            search.shrink2(vec2(9., 6.)),
            TextEdit::singleline(&mut self.query)
                .font(FontId::proportional(14.))
                .frame(false)
                .hint_text(crate::locale::tr("Поиск задач")),
        );
        let settings = r(x + room - 213., y, 109., 36.);
        s.raised(ui.painter(), settings, s.plate);
        if s.button(
            ui,
            settings,
            "Параметры",
            "Фильтр, сортировка и свойства",
            self.options || self.filter != 0 || self.order != 0,
        ) {
            self.options ^= true
        }
        let plus = r(x + room - 96., y, 96., 36.);
        s.raised(ui.painter(), plus, s.plate);
        if s.button(ui, plus, "+  Задача", "Добавить задачу", false) {
            self.add(Local::now().date_naive())
        }
        ui.add_space(15.);
        if self.options {
            crate::journal::card(ui, s, |ui| {
                ui.spacing_mut().item_spacing.y = 7.;
                ui.label(RichText::new(crate::locale::tr("Статус")).font(bold(14.)));
                let before = (self.filter, self.order);
                crate::journal::segments(
                    ui,
                    s,
                    &["Все", "Запланировано", "В работе", "Готово"],
                    &mut self.filter,
                );
                ui.label(RichText::new(crate::locale::tr("Сортировка")).font(bold(14.)));
                crate::journal::segments(
                    ui,
                    s,
                    &["Вручную", "По имени", "По сроку", "По статусу"],
                    &mut self.order,
                );
                changed |= before != (self.filter, self.order);
                if self.view == 0 {
                    ui.horizontal(|ui| {
                        crate::relations::controls(ui, s);
                        ui.label(crate::locale::tr("Группировка"));
                        ComboBox::from_id_salt("group")
                            .width(208.)
                            .selected_text(if self.group.is_empty() {
                                "Без группировки"
                            } else {
                                &self.group
                            })
                            .show_ui(ui, |ui| {
                                for key in ["", "Статус", "Срок"]
                                    .into_iter()
                                    .chain(self.fields.iter().map(String::as_str))
                                {
                                    if ui
                                        .selectable_value(
                                            &mut self.group,
                                            key.to_owned(),
                                            if key.is_empty() {
                                                "Без группировки"
                                            } else {
                                                key
                                            },
                                        )
                                        .changed()
                                    {
                                        changed = true;
                                        self.collapsed.clear()
                                    }
                                }
                            });
                    });
                }

                ui.add_space(6.);
                ui.horizontal_top(|ui| {
                    let origin = ui.next_widget_position();
                    let width = ui.available_width();
                    input(
                        ui,
                        s,
                        &mut self.new_field,
                        width - 176.,
                        "Название свойства",
                    );
                    let key = self.new_field.trim().to_owned();
                    let can_add = !key.is_empty()
                        && (!self.fields.contains(&key) || self.formulas.contains_key(&key))
                        && !["Название", "Статус", "Срок", "id"].contains(&key.as_str());
                    let b = r(origin.x + width - 166., origin.y, 166., 32.);
                    if !can_add {
                        ui.painter().rect_filled(b, 8, s.well);
                        s.text(
                            ui.painter(),
                            b.shrink2(vec2(19., 0.)),
                            "Добавить свойство",
                            FontId::proportional(13.),
                            s.muted,
                        );
                        ui.allocate_rect(b, Sense::hover());
                        return;
                    }
                    if s.button(
                        ui,
                        b,
                        if self.formulas.contains_key(&key) {
                            "Обновить формулу"
                        } else {
                            "Добавить свойство"
                        },
                        "Добавить свойство",
                        can_add,
                    ) && can_add
                    {
                        if !self.fields.contains(&key) {
                            self.fields.push(key.clone())
                        }
                        if self.expression.trim().is_empty() {
                            self.formulas.remove(&key);
                        } else {
                            self.formulas.insert(key, self.expression.trim().to_owned());
                        }
                        self.expression.clear();
                        self.recalculate();
                        self.new_field.clear();
                        changed = true
                    }
                });
                input(
                    ui,
                    s,
                    &mut self.expression,
                    ui.available_width(),
                    "Формула (необязательно)   ·   prop(\"Часы\") * 1200",
                );
                let key = self.new_field.trim().to_owned();
                if catalog.options(ui, s, self, &key) {
                    self.new_field.clear();
                    changed = true;
                }
                if !self.formulas.is_empty() {
                    for (name, expr) in &self.formulas {
                        if crate::journal::action(
                            ui,
                            s,
                            &format!("{name} = {expr}")
                                .chars()
                                .take(40)
                                .collect::<String>(),
                            false,
                        ) {
                            self.new_field = name.clone();
                            self.expression = expr.clone();
                        }
                    }
                } else if !self.fields.is_empty() {
                    ui.label(self.fields.join("   ·   "));
                }
            });
            ui.add_space(12.);
        }
        let q = self.query.to_lowercase();
        let mut items: Vec<_> = self
            .tasks
            .iter()
            .enumerate()
            .filter_map(|(i, t)| {
                ((self.filter == 0 || self.filter == t.stage + 1)
                    && (q.is_empty()
                        || t.name.to_lowercase().contains(&q)
                        || t.fields.values().any(|v| v.to_lowercase().contains(&q))))
                .then_some(i)
            })
            .collect();
        match self.order {
            1 => items.sort_by_cached_key(|&i| self.tasks[i].name.to_lowercase()),
            2 => items.sort_by_key(|&i| (self.tasks[i].undated, self.tasks[i].date)),
            3 => items.sort_by_key(|&i| self.tasks[i].stage),
            _ => {}
        }
        let mut chosen = None;
        match self.view {
            0 => {
                let base = if self.fields.is_empty() {
                    room
                } else {
                    (room - 154. * self.fields.len() as f32).max(505.)
                };
                let full = base + 154. * self.fields.len() as f32;
                ScrollArea::horizontal()
                    .id_salt("properties")
                    .auto_shrink(false)
                    .show(ui, |ui| {
                        let b = ui.allocate_space(vec2(full, 32.)).1;
                        for (j, f) in self.fields.iter().enumerate() {
                            s.text(
                                ui.painter(),
                                r(b.left() + base + 154. * j as f32, b.top(), 144., 32.),
                                f,
                                bold(13.),
                                s.muted,
                            );
                        }
                        let b = r(b.left(), b.top(), base, 32.);
                        let status = b.right() - 270.;
                        for (x, name) in [
                            (b.left() + 12., crate::locale::tr("Название")),
                            (status, crate::locale::tr("Статус")),
                            (b.right() - 115., crate::locale::tr("Срок")),
                        ] {
                            s.text(
                                ui.painter(),
                                r(x, b.top(), 125., 32.),
                                name,
                                bold(13.),
                                s.muted,
                            );
                        }
                        let mut headers = std::collections::HashMap::new();
                        if !self.group.is_empty() {
                            let mut groups =
                                std::collections::BTreeMap::<String, Vec<usize>>::new();
                            for i in items.drain(..) {
                                groups
                                    .entry(crate::relations::value(&self.tasks[i], &self.group))
                                    .or_default()
                                    .push(i);
                            }
                            for (key, rows) in groups {
                                let shown = !self.collapsed.contains(&key);
                                let marker = self.tasks.len() + headers.len();
                                headers.insert(marker, (key, rows.len(), shown));
                                items.push(marker);
                                if shown {
                                    items.extend(rows);
                                }
                            }
                        }
                        let stride = 46. + ui.spacing().item_spacing.y;
                        let origin = ui.cursor().min.y;
                        let skip = (((ui.clip_rect().top() - origin) / stride).floor().max(0.)
                            as usize)
                            .min(items.len());
                        let end = (((ui.clip_rect().bottom() - origin) / stride).ceil().max(0.)
                            as usize)
                            .clamp(skip, items.len());
                        if skip > 0 {
                            ui.add_space(skip as f32 * stride);
                        }
                        for &i in &items[skip..end] {
                            if let Some((name, n, shown)) = headers.get(&i) {
                                let (b, response) =
                                    ui.allocate_exact_size(vec2(full, 46.), Sense::click());
                                let p = ui.painter();
                                p.rect_filled(
                                    b.shrink2(vec2(0., 4.)),
                                    8,
                                    if response.hovered() {
                                        s.active
                                    } else {
                                        s.plate
                                    },
                                );
                                p.text(
                                    pos2(b.left() + 18., b.center().y),
                                    Align2::CENTER_CENTER,
                                    if *shown { "" } else { "" },
                                    icon(11.),
                                    s.muted,
                                );
                                s.text(
                                    p,
                                    r(b.left() + 36., b.top(), room - 48., 46.),
                                    &format!(
                                        "{}   ·   {n}",
                                        if name.is_empty() {
                                            "Без значения"
                                        } else {
                                            name
                                        }
                                    ),
                                    bold(14.),
                                    s.ink,
                                );
                                if response.on_hover_cursor(CursorIcon::PointingHand).clicked() {
                                    if *shown {
                                        self.collapsed.insert(name.clone());
                                    } else {
                                        self.collapsed.remove(name);
                                    }
                                    ui.ctx().request_repaint();
                                }
                                continue;
                            }
                            let t = &self.tasks[i];
                            let (b, response) =
                                ui.allocate_exact_size(vec2(full, 46.), Sense::click());
                            let p = ui.painter();
                            if response.hovered() {
                                s.raised(p, b, s.plate)
                            }
                            p.hline(b.x_range(), b.top(), (1., tint(s.ink, s.paper, 0.87)));
                            for (j, f) in self.fields.iter().enumerate() {
                                if let Some(value) = t.fields.get(f) {
                                    s.text(
                                        p,
                                        r(b.left() + base + 154. * j as f32, b.top(), 144., 46.),
                                        value,
                                        FontId::proportional(14.),
                                        s.ink,
                                    );
                                }
                            }
                            let b = r(b.left(), b.top(), base, 46.);
                            s.text(
                                p,
                                r(b.left() + 12., b.top(), base - 300., 46.),
                                &t.name,
                                FontId::proportional(15.),
                                s.ink,
                            );
                            let pill = r(status - 5., b.top() + 9., 134., 28.);
                            p.rect_filled(
                                pill,
                                7,
                                match t.stage {
                                    2 => s.active,
                                    1 => tint(s.paper, col(0xb78a41), 0.23),
                                    _ => s.plate,
                                },
                            );
                            p.text(
                                pill.center(),
                                Align2::CENTER_CENTER,
                                crate::locale::tr(STAGES[t.stage]),
                                FontId::proportional(13.),
                                s.ink,
                            );
                            s.text(
                                p,
                                r(b.right() - 115., b.top(), 113., 46.),
                                if t.undated {
                                    "Без срока".to_owned()
                                } else {
                                    t.date.format("%d.%m.%Y").to_string()
                                }
                                .as_str(),
                                FontId::proportional(14.),
                                s.muted,
                            );
                            if response.on_hover_cursor(CursorIcon::PointingHand).clicked() {
                                chosen = Some(i)
                            }
                        }
                        if end < items.len() {
                            ui.add_space((items.len() - end) as f32 * stride);
                        }
                    });
                if items.is_empty() {
                    ui.add_space(16.);
                    ui.label(crate::locale::tr("Нет задач для показа"));
                }
            }
            1 => {
                ui.columns(3, |columns| {
                    for (j, ui) in columns.iter_mut().enumerate() {
                        let ids: Vec<_> = items
                            .iter()
                            .copied()
                            .filter(|&i| self.tasks[i].stage == j)
                            .collect();
                        Frame::NONE
                            .fill(tint(s.paper, s.well, 0.56))
                            .corner_radius(10)
                            .inner_margin(10)
                            .show(ui, |ui| {
                                ui.set_min_width(ui.available_width());
                                ui.label(
                                    RichText::new(format!(
                                        "{}    {}",
                                        crate::locale::tr(STAGES[j]),
                                        ids.len()
                                    ))
                                    .font(bold(14.)),
                                );
                                ui.add_space(7.);
                                for i in ids {
                                    let t = &self.tasks[i];
                                    let (b, response) = ui.allocate_exact_size(
                                        vec2(ui.available_width(), 76.),
                                        Sense::click(),
                                    );
                                    s.shade(ui.painter(), b, 8, 4);
                                    ui.painter().rect_filled(
                                        b,
                                        8,
                                        if response.hovered() {
                                            s.active
                                        } else {
                                            s.paper
                                        },
                                    );
                                    s.text(
                                        ui.painter(),
                                        r(b.left() + 12., b.top() + 8., b.width() - 24., 28.),
                                        &t.name,
                                        bold(14.),
                                        s.ink,
                                    );
                                    s.text(
                                        ui.painter(),
                                        r(b.left() + 12., b.top() + 37., b.width() - 24., 28.),
                                        if t.undated {
                                            "Без срока".to_owned()
                                        } else {
                                            t.date.format("%d.%m.%Y").to_string()
                                        }
                                        .as_str(),
                                        FontId::proportional(13.),
                                        s.muted,
                                    );
                                    if response.on_hover_text(&t.name).clicked() {
                                        chosen = Some(i)
                                    }
                                    ui.add_space(5.);
                                }
                            });
                    }
                });
            }
            3 => {
                let columns = ((room / 220.) as usize).clamp(2, 5);
                for chunk in items.chunks(columns) {
                    let at = ui.allocate_space(vec2(room, 124.)).1;
                    let w = room / columns as f32;
                    for (j, &i) in chunk.iter().enumerate() {
                        let t = &self.tasks[i];
                        let b = r(at.left() + j as f32 * w, at.top(), w - 9., 115.);
                        let click = ui
                            .interact(b, ui.make_persistent_id(("gallery", i)), Sense::click())
                            .on_hover_text(&t.name);
                        s.shade(ui.painter(), b, 10, 6);
                        ui.painter().rect_filled(
                            b,
                            10,
                            if click.hovered() { s.active } else { s.plate },
                        );
                        s.text(
                            ui.painter(),
                            r(b.left() + 14., b.top() + 10., b.width() - 28., 24.),
                            crate::locale::tr(STAGES[t.stage]),
                            FontId::proportional(13.),
                            s.accent,
                        );
                        s.text(
                            ui.painter(),
                            r(b.left() + 14., b.top() + 39., b.width() - 28., 29.),
                            &t.name,
                            bold(16.),
                            s.ink,
                        );
                        let when = if t.undated {
                            "Без срока".into()
                        } else {
                            t.date.format("%d.%m.%Y").to_string()
                        };
                        s.text(
                            ui.painter(),
                            r(b.left() + 14., b.top() + 76., b.width() - 28., 24.),
                            &when,
                            FontId::proportional(14.),
                            s.muted,
                        );
                        if click.clicked() {
                            chosen = Some(i)
                        }
                    }
                }
            }
            4 => {
                for &i in &items {
                    let t = &mut self.tasks[i];
                    let mut done = t.stage == 2;
                    ui.horizontal(|ui| {
                        if s.check(ui, &mut done, crate::locale::tr(""), false)
                            .changed()
                        {
                            t.stage = if done { 2 } else { 0 };
                            changed = true
                        }
                        let (b, resp) =
                            ui.allocate_exact_size(vec2(ui.available_width(), 40.), Sense::click());
                        if resp.hovered() {
                            ui.painter().rect_filled(b, 8, s.plate);
                        }
                        s.text(
                            ui.painter(),
                            r(b.left() + 8., b.top(), b.width() - 139., 40.),
                            &t.name,
                            FontId::proportional(16.),
                            if done { s.muted } else { s.ink },
                        );
                        s.text(
                            ui.painter(),
                            r(b.right() - 125., b.top(), 120., 40.),
                            crate::locale::tr(STAGES[t.stage]),
                            FontId::proportional(13.),
                            s.muted,
                        );
                        if resp.clicked() {
                            chosen = Some(i)
                        }
                    });
                }
            }
            5 => {
                let mut dated = items.clone();
                dated.sort_by_key(|&i| (self.tasks[i].undated, self.tasks[i].date));
                let first = dated.first().map_or(self.month, |&i| self.tasks[i].date);
                let last = dated
                    .iter()
                    .rev()
                    .find(|&&i| !self.tasks[i].undated)
                    .map_or(first, |&i| self.tasks[i].date);
                let span = (last - first).num_days().max(1) as f32;
                let b = ui.allocate_space(vec2(room, 29.)).1;
                let start = b.left() + (room * 0.33).min(255.);
                let length = b.right() - start - 98.;
                for k in 0..4 {
                    let d = first
                        .checked_add_days(Days::new((span * k as f32 / 3.).round() as u64))
                        .unwrap_or(first);
                    s.text(
                        ui.painter(),
                        r(start + length * k as f32 / 3., b.top(), 90., 28.),
                        &d.format("%d.%m").to_string(),
                        bold(13.),
                        s.muted,
                    );
                }
                for i in dated {
                    let t = &self.tasks[i];
                    let (b, resp) = ui.allocate_exact_size(vec2(room, 44.), Sense::click());
                    s.text(
                        ui.painter(),
                        r(b.left() + 5., b.top(), start - b.left() - 18., 44.),
                        &t.name,
                        FontId::proportional(15.),
                        s.ink,
                    );
                    ui.painter()
                        .hline(start..=b.right(), b.center().y, (1., s.well));
                    let at = if t.undated {
                        start
                    } else {
                        start + length * (t.date - first).num_days() as f32 / span
                    };
                    let tag = r(at, b.top() + 7., 96., 30.);
                    s.raised(
                        ui.painter(),
                        tag,
                        if resp.hovered() || t.stage == 2 {
                            s.active
                        } else {
                            s.plate
                        },
                    );
                    ui.painter().text(
                        tag.center(),
                        Align2::CENTER_CENTER,
                        if t.undated {
                            "Без срока".into()
                        } else {
                            t.date.format("%d.%m.%Y").to_string()
                        },
                        FontId::proportional(13.),
                        s.ink,
                    );
                    if resp.on_hover_text(&t.name).clicked() {
                        chosen = Some(i)
                    }
                }
            }
            _ => {
                let b = ui.allocate_space(vec2(room, 34.)).1;
                s.text(
                    ui.painter(),
                    b,
                    &format!(
                        "{} {}",
                        MONTHS[self.month.month0() as usize],
                        self.month.year()
                    ),
                    bold(17.),
                    s.ink,
                );
                for (i, label) in ["", "Сегодня", ""].iter().enumerate() {
                    if s.button(
                        ui,
                        r(
                            b.right() - [153., 117., 34.][i],
                            b.top(),
                            [34., 80., 34.][i],
                            32.,
                        ),
                        label,
                        label,
                        false,
                    ) {
                        self.month = match i {
                            0 => self.month.checked_sub_months(Months::new(1)),
                            1 => Local::now().date_naive().with_day(1),
                            _ => self.month.checked_add_months(Months::new(1)),
                        }
                        .unwrap_or(self.month);
                        changed = true
                    }
                }
                let start = self.month.weekday().num_days_from_monday() as usize;
                let cell = room / 7.;
                let b = ui.allocate_space(vec2(room, 25.)).1;
                for (i, h) in ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"]
                    .iter()
                    .enumerate()
                {
                    s.text(
                        ui.painter(),
                        r(b.left() + i as f32 * cell + 7., b.top(), 40., 24.),
                        h,
                        bold(13.),
                        s.muted,
                    )
                }
                let today = Local::now().date_naive();
                let mut add = None;
                for week in 0..6 {
                    if week > 0 && self.month.with_day((week * 7 + 1 - start) as u32).is_none() {
                        break;
                    }
                    let mut week_days: [Vec<usize>; 7] = Default::default();
                    for &i in &items {
                        let date = self.tasks[i].date;
                        let day = start + date.day0() as usize;
                        if !self.tasks[i].undated
                            && date.year() == self.month.year()
                            && date.month() == self.month.month()
                            && day / 7 == week
                        {
                            week_days[day % 7].push(i)
                        }
                    }
                    let height =
                        29. + 27. * week_days.iter().map(Vec::len).max().unwrap_or(0).max(2) as f32;
                    let b = ui.allocate_space(vec2(room, height)).1;
                    for (d, ids) in week_days.iter().enumerate() {
                        let Some(day) = (week * 7 + d + 1usize)
                            .checked_sub(start)
                            .and_then(|n| self.month.with_day(n as u32))
                        else {
                            continue;
                        };
                        let c = r(b.left() + cell * d as f32, b.top(), cell - 3., height);
                        ui.painter().rect_filled(
                            c,
                            7,
                            if day == today {
                                s.active
                            } else {
                                tint(s.paper, s.plate, 0.7)
                            },
                        );

                        let head = r(c.left() + 6., c.top(), c.width() - 12., 25.);
                        s.text(
                            ui.painter(),
                            head,
                            &day.day().to_string(),
                            bold(13.),
                            s.muted,
                        );
                        ui.painter().text(
                            head.right_center(),
                            Align2::RIGHT_CENTER,
                            "+",
                            FontId::proportional(15.),
                            s.muted,
                        );
                        if ui
                            .interact(head, ui.make_persistent_id(("day", day)), Sense::click())
                            .on_hover_text("Добавить задачу")
                            .clicked()
                        {
                            add = Some(day)
                        }
                        for (k, &i) in ids.iter().enumerate() {
                            let pill = r(
                                c.left() + 4.,
                                c.top() + 26. + 27. * k as f32,
                                c.width() - 8.,
                                25.,
                            );
                            ui.painter().rect_filled(pill, 5, s.active);
                            s.text(
                                ui.painter(),
                                pill.shrink2(vec2(5., 0.)),
                                &self.tasks[i].name,
                                FontId::proportional(12.),
                                s.ink,
                            );
                            if ui
                                .interact(pill, ui.make_persistent_id(("task", i)), Sense::click())
                                .on_hover_text(&self.tasks[i].name)
                                .clicked()
                            {
                                chosen = Some(i)
                            }
                        }
                    }
                }
                if let Some(day) = add {
                    self.add(day)
                }
            }
        }
        if let Some(i) = chosen {
            self.editing = Some((Some(i), self.tasks[i].clone()))
        }
        if let Some((id, mut task)) = self.editing.take() {
            let mut open = true;
            let mut commit = false;
            let mut remove = false;
            Window::new(crate::locale::tr("Задача"))
                .open(&mut open)
                .fade_in(false)
                .collapsible(false)
                .resizable(false)
                .anchor(Align2::CENTER_CENTER, Vec2::ZERO)
                .frame(
                    Frame::window(&ui.ctx().style())
                        .fill(s.paper)
                        .inner_margin(20)
                        .stroke(Stroke::NONE)
                        .corner_radius(12),
                )
                .show(ui.ctx(), |ui| {
                    ui.set_width(384.);
                    let cell = |ui: &mut Ui| {
                        ui.add_space(8.);
                        ui.allocate_space(vec2(384., 38.)).1
                    };
                    let b = cell(ui);
                    ui.painter().rect_filled(b, 8, s.well);
                    let edit = ui.place(
                        b.shrink2(vec2(12., 6.)),
                        TextEdit::singleline(&mut task.name)
                            .frame(false)
                            .vertical_align(Align::Center)
                            .font(FontId::proportional(16.))
                            .hint_text(crate::locale::tr("Название задачи")),
                    );
                    let b = cell(ui);
                    ui.painter().rect_filled(b, 9, s.well);
                    for (k, name) in STAGES.iter().enumerate() {
                        if s.button(
                            ui,
                            r(b.left() + 3. + 126. * k as f32, b.top() + 3., 126., 32.),
                            name,
                            name,
                            task.stage == k,
                        ) {
                            task.stage = k
                        }
                    }
                    if !self.fields.is_empty() {
                        ScrollArea::vertical()
                            .max_height(122.)
                            .id_salt("fields")
                            .show(ui, |ui| {
                                ui.spacing_mut().item_spacing.y = 6.;
                                crate::formula::update(&self.formulas, &mut task.fields);
                                for f in &self.fields {
                                    ui.horizontal(|ui| {
                                        ui.add_sized([128., 32.], Label::new(f).truncate());
                                        if let Some(db) = self.schema.targets.get(f) {
                                            catalog.picker(ui, s, &mut task, f, db);
                                            return;
                                        }
                                        if self.schema.rollups.contains_key(f) {
                                            ui.label(
                                                task.fields.get(f).cloned().unwrap_or_default(),
                                            );
                                            return;
                                        }
                                        if let Some(expr) = self.formulas.get(f) {
                                            ui.label(
                                                task.fields.get(f).cloned().unwrap_or_default(),
                                            )
                                            .on_hover_text(expr);
                                            return;
                                        }
                                        input(
                                            ui,
                                            s,
                                            task.fields.entry(f.clone()).or_default(),
                                            218.,
                                            "Значение",
                                        );
                                    });
                                }
                            });
                    }
                    s.check(ui, &mut task.undated, crate::locale::tr("Без срока"), false);
                    let b = cell(ui);
                    s.text(ui.painter(), b, crate::locale::tr("Срок"), bold(14.), s.ink);
                    let group = r(b.left() + 74., b.top(), 202., 36.);
                    s.raised(ui.painter(), group, s.plate);
                    ui.painter().text(
                        group.center(),
                        Align2::CENTER_CENTER,
                        task.date.format("%d.%m.%Y").to_string(),
                        FontId::proportional(15.),
                        s.ink,
                    );
                    for (k, g) in ["", ""].iter().enumerate() {
                        if s.button(
                            ui,
                            r(group.left() + 166. * k as f32, group.top(), 36., 36.),
                            g,
                            if k == 0 {
                                "На день раньше"
                            } else {
                                "На день позже"
                            },
                            false,
                        ) {
                            task.undated = false;
                            task.date = if k == 0 {
                                task.date.checked_sub_days(Days::new(1))
                            } else {
                                task.date.checked_add_days(Days::new(1))
                            }
                            .unwrap_or(task.date)
                        }
                    }
                    if s.button(
                        ui,
                        r(b.right() - 97., b.top(), 97., 36.),
                        "Сегодня",
                        "Сегодня",
                        false,
                    ) {
                        task.undated = false;
                        task.date = Local::now().date_naive()
                    }
                    let b = cell(ui);
                    if id.is_some() {
                        remove = s.button(
                            ui,
                            r(b.left(), b.top(), 142., 36.),
                            "Удалить задачу",
                            "Удалить задачу",
                            false,
                        )
                    }
                    let save = r(b.right() - 135., b.top(), 135., 36.);
                    if task.name.trim().is_empty() {
                        ui.painter().rect_filled(save, 8, s.well);
                        ui.painter().text(
                            save.center(),
                            Align2::CENTER_CENTER,
                            "Сохранить",
                            bold(13.),
                            s.muted,
                        );
                    } else {
                        commit = s.button(ui, save, "Сохранить", "Сохранить", true)
                            || (edit.lost_focus() && ui.input(|i| i.key_pressed(Key::Enter)));
                    }
                });
            if commit {
                crate::formula::update(&self.formulas, &mut task.fields);
                self.month = task.date.with_day(1).unwrap();
                if let Some(i) = id {
                    self.tasks[i] = task
                } else {
                    self.tasks.push(task)
                }
                changed = true
            } else if let Some(i) = id.filter(|_| remove) {
                self.tasks.remove(i);
                changed = true
            } else if open {
                self.editing = Some((id, task))
            }
        }
        changed
    }
}

fn input(ui: &mut Ui, s: Skin, value: &mut String, width: f32, hint: &str) {
    let b = ui.allocate_space(vec2(width, 32.)).1;
    ui.painter().rect_filled(b, 8, s.well);
    ui.place(
        b.shrink2(vec2(10., 4.)),
        TextEdit::singleline(value)
            .frame(false)
            .vertical_align(Align::Center)
            .hint_text(hint),
    );
}
