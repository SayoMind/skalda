use std::{cell::Cell, collections::HashMap, sync::LazyLock};
pub const NAMES: [&str; 12] = [
    "Русский",
    "English",
    "Español",
    "Deutsch",
    "Français",
    "Italiano",
    "Português (Brasil)",
    "Türkçe",
    "简体中文",
    "日本語",
    "한국어",
    "العربية",
];
macro_rules! catalog {
    ($id:literal) => {
        include_str!(concat!(
            "../../../src/Skalda.Core/Localization/Strings/",
            $id,
            ".json"
        ))
    };
}
const DATA: [&str; 12] = [
    catalog!("ru-RU"),
    catalog!("en-US"),
    catalog!("es-ES"),
    catalog!("de-DE"),
    catalog!("fr-FR"),
    catalog!("it-IT"),
    catalog!("pt-BR"),
    catalog!("tr-TR"),
    catalog!("zh-CN"),
    catalog!("ja-JP"),
    catalog!("ko-KR"),
    catalog!("ar-SA"),
];
thread_local! {static ACTIVE:Cell<usize>=const{Cell::new(0)};}
pub fn select(index: usize) {
    ACTIVE.set(index.min(11))
}
type Dict = HashMap<String, String>;
fn dictionary(raw: &str) -> Dict {
    let mut map = Dict::new();
    for (k, v) in
        serde_json::from_str::<std::collections::BTreeMap<String, serde_json::Value>>(raw).unwrap()
    {
        if let Some(s) = v.as_str() {
            map.insert(k, s.to_owned());
        } else if let Some(obj) = v.as_object() {
            for (form, s) in obj {
                if let Some(s) = s.as_str() {
                    map.insert(format!("{k}.{form}"), s.to_owned());
                }
            }
        }
    }
    map
}
static WORDS: LazyLock<Vec<Dict>> = LazyLock::new(|| {
    let mut keys: Dict = dictionary(DATA[0])
        .into_iter()
        .collect::<std::collections::BTreeMap<_, _>>()
        .into_iter()
        .map(|(k, v)| (v, k))
        .collect();
    for (word, key) in [
        ("Новая страница   Ctrl+N", "shell.newPageTip"),
        ("Свернуть панель", "shell.hideSidebar"),
        ("Создать страницу", "shell.newPage"),
        ("Новая вложенная страница", "shell.addSubpage"),
        ("Во всю ширину", "page.fullWidth"),
        ("Без обложки", "cover.removeAction"),
        ("Горные хребты", "cover.a.pine-ridge"),
        ("Северное сияние", "cover.a.aurora-whisper"),
        ("Песчаные дюны", "cover.a.ochre-dunes"),
        ("Хранилище", "cat.storage"),
        ("Создать резервную копию", "sto.backupNow"),
        ("Открыть папку копий", "sto.openBackupFolder"),
        ("Открыть папку заметок", "sto.openFolder"),
        ("Из шаблона", "new.fromTemplate"),
        ("Обратные ссылки", "link.backlinks"),
        ("История версий", "his.title"),
        ("Заголовок", "blockkind.heading_1"),
        ("Нумерация", "blockkind.numbered"),
        ("Переключатель", "blockkind.toggle"),
        ("Заметка", "blockkind.callout"),
        ("Колонки", "blockkind.columns2"),
        ("Содержание", "blockkind.toc"),
        ("Блок", "block.options"),
        ("Создать трекер задач", "tpl.projects"),
        ("Параметры", "common.settings"),
        ("Запланировано", "db.notStarted"),
        ("Название свойства", "db.newProperty"),
        ("Поиск задач", "common.search"),
        ("Свойство", "db.properties"),
        ("Выберите базу", "db.relatedDatabase"),
        ("Добавить сводку", "db.rollup"),
        ("Введите текст", "ph.callout"),
        ("Загол.", "ph.heading1"),
        ("Язык интерфейса", "gen.language"),
        ("Тёмная тема", "shell.themeDark"),
        ("Интерфейс", "cat.general"),
        ("Ссылки", "link.title"),
        ("Новая задача", "db.newRow"),
        ("Название задачи", "page.title"),
        ("Без названия", "common.untitled"),
        ("В папке", "sto.openFolder"),
        ("Обложка", "cover.title"),
        ("Задача", "blockkind.todo"),
        ("Скопировать код", "common.copy"),
        ("Открыть папку", "sto.openBackupFolder"),
        ("Сменить тему", "app.theme"),
        ("Создать", "common.create"),
        ("В корзину", "shell.moveToTrash"),
        ("Добавить связь", "db.relatedDatabase"),
        ("Сообщение", "common.info"),
    ] {
        keys.insert(word.into(), key.into());
    }
    let manual = include_str!("translations.txt");
    DATA.iter()
        .enumerate()
        .map(|(i, data)| {
            let d = dictionary(data);
            let mut out: Dict = keys
                .iter()
                .filter_map(|(name, key)| {
                    Some((
                        name.clone(),
                        d.get(key)?.replace(": {0}", "").replace("{0}", ""),
                    ))
                })
                .collect();
            for line in manual.lines() {
                let words: Vec<_> = line.split('|').collect();
                if words.len() == 12 {
                    out.insert(words[0].into(), words[i].into());
                }
            }
            if i == 11 {
                for v in out.values_mut() {
                    *v = visual(v);
                }
            }
            out
        })
        .collect()
});
pub fn visual(text: &str) -> String {
    if !text.chars().any(|c| ('\u{600}'..='\u{6ff}').contains(&c)) {
        return text.to_owned();
    }
    let text = arabic_reshaper::arabic_reshape(text);
    let info = unicode_bidi::BidiInfo::new(&text, Some(unicode_bidi::Level::rtl()));
    info.paragraphs
        .iter()
        .map(|p| info.reorder_line(p, p.range.clone()).into_owned())
        .collect()
}
pub fn tr(s: &str) -> &str {
    let i = ACTIVE.get();
    if i == 0 {
        return s;
    }
    WORDS[i].get(s).map(String::as_str).unwrap_or(s)
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn locales() {
        assert_ne!(visual("العربية"), "العربية");
        for i in 1..12 {
            select(i);
            for word in [
                "Поиск",
                "Настройки",
                "Пространство",
                "Избранное",
                "Недавние",
                "Язык интерфейса",
            ] {
                assert_ne!(tr(word), word, "{i} {word}");
            }
        }
        select(0);
        assert_eq!(tr("Поиск"), "Поиск");
    }
}
