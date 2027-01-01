use super::*;
fn check(samples: &[(&str, &str)]) {
    for &(src, expected) in samples {
        assert_eq!(
            evaluate(src, &Map::new()).map(|x| x.render()).as_deref(),
            Some(expected),
            "{src}"
        )
    }
}
#[test]
fn dates_and_ranges() {
    check(&[
        ("dateAdd('2024-01-31',1,'months')", "2024-02-29"),
        ("dateSubtract('2024-02-29',1,'year')", "2023-02-28"),
        ("dateAdd('2024-12-31',1,'quarter')", "2025-03-31"),
        ("dateBetween('2027-03-14','2026-03-15','years')", "0"),
        ("dateBetween('2026-03-16','2027-03-15','months')", "-11"),
        ("dateBetween('2024-03-01','2024-02-28','hours')", "48"),
        (
            "dateRange('2027-01-01','2027-01-30').dateAdd(2,'days').end()",
            "2027-02-01",
        ),
        (
            "parseDate('20.01.2027').formatDate('dddd Do MMMM YYYY [в] h:mm A')",
            "Wednesday 20th January 2027 в 12:00 AM",
        ),
        ("timestamp(fromTimestamp(-1234))", "-1234"),
        ("week('2021-01-01')", "53"),
        ("day('2021-01-01')", "5"),
        ("dateAdd('2026-01-01',90,'minutes')", "2026-01-01T01:30"),
        ("now() >= today()", "true"),
    ]);
}
#[test]
fn scopes_and_methods() {
    check(&[
        ("1.5e2 + .5", "150.5"),
        ("1 < 2 and 2 < 3 or false", "true"),
        ("false or not false", "true"),
        ("null=='' and empty([]) and !empty(false)", "true"),
        ("'Skalda notes'.length", "12"),
        ("[3,9,6].filter(current>4).map(index+current).sum()", "16"),
        ("[3,9,6].find(current>5)", "9"),
        ("[3,9,6].findIndex(current==6)", "2"),
        ("[3,9,6].count(current>=6)", "2"),
        (
            "[3,9,6].some(current>8) and [3,9,6].every(current>2)",
            "true",
        ),
        ("[1,2,3].map(let(sq,current*current,sq+1)).sum()", "17"),
        ("[[1,2],[3]].map(current.map(current*10).sum()).sum()", "60"),
        ("[1,[2,3],2].flat().unique().reverse().join('-')", "3-2-1"),
        ("lets(a,2,b,a+1,a*b)", "6"),
        ("sort([3,9,6],0-current).first()", "9"),
        ("min(3,[1,7],5)", "1"),
        ("concat([1],[2]).at(-1)", "2"),
        ("split('Ира,Алла',',').sort().join(' · ')", "Алла · Ира"),
        ("match('a1b22','[0-9]+').join('/')", "1/22"),
        ("replaceAll('a1b22','([0-9]+)','<$1>')", "a<1>b<22>"),
        ("replace('a-b-c','-','+')", "a+b-c"),
        ("test('город','^гор')", "true"),
    ]);
}
#[test]
fn typed_dependencies() {
    let mut task = crate::tasks::Task {
        undated: false,
        date: chrono::NaiveDate::from_ymd_opt(2024, 2, 28).unwrap(),
        ..crate::tasks::Tracker::new(true).tasks.remove(0)
    };
    let rules = Map::from([
        (
            "Даты".into(),
            "[prop('Срок'),dateAdd(prop('Срок'),1,'days')]".into(),
        ),
        (
            "Итог".into(),
            "prop('Даты').map(current.formatDate('DD.MM')).join(' / ')".into(),
        ),
    ]);
    update_task(&rules, &Map::new(), &mut task);
    assert_eq!(task.fields["Итог"], "28.02 / 29.02");
}
#[test]
fn invalid_inputs() {
    for src in [
        "dateAdd('9999-12-31',1,'day')",
        "fromTimestamp(1e99)",
        "parseDate('2026-02-29')",
        "dateAdd(today(),2,'fortnights')",
        "test('x','[')",
        "split(repeat('x',5000))",
        "[1,2].map(unknown)",
        "[1,2].map(1/0)",
        "[1,2].map(repeat('x',40000))",
    ] {
        assert!(evaluate(src, &Map::new()).is_none(), "{src}");
    }
}

#[test]
fn repeated_pattern_in_large_table() {
    let rows = Map::new();
    let start = std::time::Instant::now();
    for i in 0..5000 {
        let expr = format!("match('Заказ {i}', '[0-9]+').first().toNumber()");
        assert_eq!(eval(&expr, &rows), Some(i as f64));
    }
    println!("5000 rows: {:?}", start.elapsed());
}
