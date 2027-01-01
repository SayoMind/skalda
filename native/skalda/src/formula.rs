//! Scalar subset of C7 expressions. Parse a bounded grammar without executing code.
use std::collections::{BTreeMap, HashSet};
type Map = BTreeMap<String, String>;
fn numeric(name: &str, args: &mut [f64]) -> Option<f64> {
    use std::f64::consts::{E, PI};
    let value = match (name, &*args) {
        ("pi", []) => PI,
        ("e", []) => E,
        ("subtract", [a, b]) => a - b,
        ("add", [a, b]) => a + b,
        ("multiply", [a, b]) => a * b,
        ("divide", [a, b]) => a / b,
        ("mod", [a, b]) => a % b,
        ("pow", [a, b]) => a.powf(*b),
        ("sqrt", [a]) => a.sqrt(),
        ("cbrt", [a]) => a.cbrt(),
        ("abs", [a]) => a.abs(),
        ("sign", [a]) => {
            if *a == 0. {
                0.
            } else {
                a.signum()
            }
        }
        ("round", [a] | [a, _]) => {
            let f = 10f64.powf(args.get(1).copied().unwrap_or_default().trunc());
            (a * f + 0.5).floor() / f
        }
        ("floor", [a]) => a.floor(),
        ("ceil", [a]) => a.ceil(),
        ("exp", [a]) => a.exp(),
        ("ln", [a]) => a.ln(),
        ("log10", [a]) => a.log10(),
        ("log2", [a]) => a.log2(),
        (_, []) => return None,
        ("min", xs) => xs.iter().copied().reduce(f64::min)?,
        ("max", xs) => xs.iter().copied().reduce(f64::max)?,
        ("sum", xs) => xs.iter().sum(),
        ("average" | "mean", xs) => xs.iter().sum::<f64>() / xs.len() as f64,
        ("median", _) => {
            args.sort_unstable_by(f64::total_cmp);
            let mid = args.len() / 2;
            if args.len().is_multiple_of(2) {
                args[mid - 1].midpoint(args[mid])
            } else {
                args[mid]
            }
        }
        _ => return None,
    };
    value.is_finite().then_some(value)
}
#[derive(Clone, Debug, PartialEq)]
enum Value {
    Number(f64),
    Text(String),
    Bool(bool),
    Empty,
}
use Value::*;
impl Value {
    fn number(&self) -> Option<f64> {
        match self {
            Number(n) => Some(*n),
            Empty => Some(0.),
            _ => None,
        }
    }
    fn truth(&self) -> bool {
        match self {
            Number(n) => *n != 0.,
            Text(s) => !s.is_empty(),
            Bool(b) => *b,
            Empty => false,
        }
    }
    fn render(&self) -> String {
        match self {
            Number(n) => n.to_string(),
            Text(s) => s.clone(),
            Bool(b) => b.to_string(),
            Empty => String::new(),
        }
    }
    fn field(raw: &str) -> Option<Self> {
        if raw.len() > 65536 {
            return None;
        }
        let s = raw.trim();
        Some(match s {
            "" => Empty,
            "true" => Bool(true),
            "false" => Bool(false),
            "#Ошибка" => return None,
            _ => match s.replace(',', ".").parse::<f64>() {
                Ok(x) if x.is_finite() => Number(x),
                _ => Text(raw.into()),
            },
        })
    }
    fn checked(self) -> Option<Self> {
        match &self {
            Number(x) if !x.is_finite() => None,
            Text(t) if t.len() > 65536 => None,
            _ => Some(self),
        }
    }
    fn binary(self, op: &str, r: Self) -> Option<Self> {
        let value = match op {
            "==" => Bool(self == r),
            "!=" => Bool(self != r),
            "&&" => Bool(self.truth() && r.truth()),
            "||" => Bool(self.truth() || r.truth()),
            "<" | ">" | "<=" | ">=" => {
                let ord = match (&self, &r) {
                    (Text(a), Text(b)) => a.cmp(b),
                    (Bool(a), Bool(b)) => a.cmp(b),
                    _ => self.number()?.partial_cmp(&r.number()?)?,
                };
                Bool(match op {
                    "<" => ord.is_lt(),
                    ">" => ord.is_gt(),
                    "<=" => ord.is_le(),
                    _ => ord.is_ge(),
                })
            }
            "+" if matches!(self, Text(_)) || matches!(r, Text(_)) => {
                Text(self.render() + &r.render())
            }
            _ => {
                let a = self.number()?;
                let b = r.number()?;
                Number(match op {
                    "+" => a + b,
                    "-" => a - b,
                    "*" => a * b,
                    "/" => a / b,
                    "%" => a % b,
                    "^" => a.powf(b),
                    _ => return None,
                })
            }
        };
        value.checked()
    }
}
fn call(name: &str, args: &[Value]) -> Option<Value> {
    use unicode_segmentation::UnicodeSegmentation;
    let v = match (name, args) {
        ("not", [x]) => Bool(!x.truth()),
        ("empty", [x]) => Bool(!x.truth()),
        ("equal", [a, b]) => Bool(a == b),
        ("unequal", [a, b]) => Bool(a != b),
        ("add", [a, b]) => a.clone().binary("+", b.clone())?,
        ("toNumber", [x]) => match x {
            Text(t) => Number(t.trim().parse().ok()?),
            Bool(b) => Number(u8::from(*b) as f64),
            _ => x.clone(),
        },
        ("length", [x]) => Number(x.render().graphemes(true).count() as f64),
        ("lower", [x]) => Text(x.render().to_lowercase()),
        ("upper", [x]) => Text(x.render().to_uppercase()),
        ("format" | "unstyle", [x]) => Text(x.render()),
        ("trim", [x]) => Text(x.render().trim().into()),
        ("contains" | "includes", [a, b]) => Bool(a.render().contains(&b.render())),
        ("startsWith", [a, b]) => Bool(a.render().starts_with(&b.render())),
        ("endsWith", [a, b]) => Bool(a.render().ends_with(&b.render())),
        ("slice" | "substring", [x, start] | [x, start, _]) => {
            let units: Vec<_> = x.render().encode_utf16().collect();
            let len = units.len() as i64;
            let norm = |n: f64| {
                let i = n as i64;
                (if i < 0 { len + i } else { i }).clamp(0, len) as usize
            };
            let a = norm(start.number()?);
            let b = if let Some(end) = args.get(2) {
                norm(end.number()?).max(a)
            } else {
                units.len()
            };
            Text(String::from_utf16_lossy(&units[a..b]))
        }
        ("padStart" | "padEnd", [x, count] | [x, count, _]) => {
            let s = x.render();
            let width = (count.number()? as usize).min(10000);
            let pad = args
                .get(2)
                .map(Value::render)
                .filter(|p| !p.is_empty())
                .unwrap_or_else(|| " ".into());
            let units: Vec<_> = pad
                .encode_utf16()
                .cycle()
                .take(width.saturating_sub(s.encode_utf16().count()))
                .collect();
            let fill = String::from_utf16_lossy(&units);
            Text(if name == "padStart" {
                fill + &s
            } else {
                s + &fill
            })
        }
        ("repeat", [a, b]) => {
            let s = a.render();
            if b.number()?.trunc() < 0. {
                return None;
            }
            let n = b.number()? as usize;
            if n > 65536 || s.len().checked_mul(n)? > 65536 {
                return None;
            }
            Text(s.repeat(n))
        }
        ("concat", xs) if !xs.is_empty() => Text(xs.iter().map(Value::render).collect()),
        _ => {
            let mut ns = args
                .iter()
                .filter(|x| {
                    !matches!(x, Empty)
                        || !matches!(name, "sum" | "mean" | "average" | "median" | "min" | "max")
                })
                .map(Value::number)
                .collect::<Option<Vec<_>>>()?;
            if ns.is_empty()
                && !args.is_empty()
                && matches!(name, "sum" | "mean" | "average" | "median" | "min" | "max")
            {
                if name == "sum" { Number(0.) } else { Empty }
            } else {
                Number(numeric(name, &mut ns)?)
            }
        }
    };
    v.checked()
}
struct Parser<'a> {
    rest: &'a str,
    fields: &'a Map,
    computed: &'a BTreeMap<String, Value>,
}
impl Parser<'_> {
    fn eat(&mut self, token: &str) -> bool {
        self.rest = self.rest.trim_start();
        if let Some(after) = self.rest.strip_prefix(token) {
            self.rest = after;
            true
        } else {
            false
        }
    }
    fn quoted(&mut self) -> Option<String> {
        let delim = self.rest.chars().next()?;
        if !matches!(delim, '"' | '\'') {
            return None;
        }
        let mut out = String::new();
        let mut chars = self.rest[1..].chars();
        while let Some(c) = chars.next() {
            if c == delim {
                self.rest = chars.as_str();
                return Some(out);
            }
            out.push(if c == '\\' {
                match chars.next()? {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    other => other,
                }
            } else {
                c
            });
        }
        None
    }
    fn function(&mut self, name: &str, depth: usize, run: bool) -> Option<Value> {
        let mut args = Vec::new();
        let mut result = None;
        let mut condition = false;
        let mut budget = 65536usize;
        if !self.eat(")") {
            loop {
                let i = args.len();
                let active = match name {
                    "if" => i == 0 || if i == 1 { condition } else { !condition },
                    "ifs" => result.is_none() && (i % 2 == 0 || condition),
                    "and" | "or" => result.is_none(),
                    _ => true,
                };
                let arg = self.expression(0, depth + 1, run && active)?;
                if let Text(t) = &arg {
                    budget = budget.checked_sub(t.len())?;
                }
                if active && run {
                    match name {
                        "if" | "ifs" if i % 2 == 0 && (name == "ifs" || i == 0) => {
                            condition = arg.truth()
                        }
                        "if" | "ifs" => result = Some(arg.clone()),
                        "and" if !arg.truth() => result = Some(Bool(false)),
                        "or" if arg.truth() => result = Some(Bool(true)),
                        _ => {}
                    }
                }
                args.push(arg);
                if self.eat(")") {
                    break;
                }
                if !self.eat(",") {
                    return None;
                }
            }
        }
        if !run {
            return Some(Empty);
        }
        match (name, args.as_slice()) {
            ("prop", [Text(key)]) => self
                .computed
                .get(key)
                .cloned()
                .or_else(|| Value::field(self.fields.get(key)?)),
            ("if", [_, _, _]) => result,
            ("ifs", xs) if xs.len() >= 2 => Some(result.unwrap_or_else(|| {
                if xs.len() % 2 == 1 {
                    xs.last().unwrap().clone()
                } else {
                    Empty
                }
            })),
            ("and" | "or", xs) if !xs.is_empty() => Some(result.unwrap_or(Bool(name == "and"))),
            _ => call(name, &args),
        }
    }
    fn expression(&mut self, min: u8, depth: usize, run: bool) -> Option<Value> {
        if depth > 40 {
            return None;
        }
        let mut v = if self.eat("-") {
            let x = self.expression(8, depth + 1, run)?;
            if run { Number(-x.number()?) } else { Empty }
        } else if self.eat("!") {
            Bool(!self.expression(8, depth + 1, run)?.truth())
        } else if self.eat("(") {
            let a = self.expression(0, depth + 1, run)?;
            self.eat(")").then_some(a)?
        } else if self.rest.starts_with(['"', '\'']) {
            Text(self.quoted()?)
        } else if self.rest.starts_with(|c: char| c.is_ascii_alphabetic()) {
            let i = self
                .rest
                .bytes()
                .take_while(|c| c.is_ascii_alphanumeric())
                .count();
            let name = &self.rest[..i];
            self.rest = &self.rest[i..];
            match name {
                "true" => Bool(true),
                "false" => Bool(false),
                "null" => Empty,
                _ => {
                    if !self.eat("(") {
                        return None;
                    }
                    self.function(name, depth, run)?
                }
            }
        } else {
            let n = self
                .rest
                .bytes()
                .take_while(|b| b.is_ascii_digit() || *b == b'.')
                .count();
            let f = self.rest[..n].parse().ok()?;
            self.rest = &self.rest[n..];
            Number(f).checked()?
        };
        loop {
            self.rest = self.rest.trim_start();
            let Some((op, p)) = [
                ("?", 1),
                ("||", 2),
                ("&&", 3),
                ("==", 4),
                ("!=", 4),
                ("<=", 5),
                (">=", 5),
                ("<", 5),
                (">", 5),
                ("+", 6),
                ("-", 6),
                ("*", 7),
                ("/", 7),
                ("%", 7),
                ("^", 9),
            ]
            .into_iter()
            .find(|(op, _)| self.rest.starts_with(op)) else {
                break;
            };
            if p < min {
                break;
            }
            self.rest = &self.rest[op.len()..];
            if op == "?" {
                let cond = v.truth();
                let yes = self.expression(0, depth + 1, run && cond)?;
                if !self.eat(":") {
                    return None;
                }
                let no = self.expression(1, depth + 1, run && !cond)?;
                v = if cond { yes } else { no };
                continue;
            }
            let rhs = run
                && match op {
                    "&&" => v.truth(),
                    "||" => !v.truth(),
                    _ => true,
                };
            let b = self.expression(if op == "^" { p } else { p + 1 }, depth + 1, rhs)?;
            v = if run { v.binary(op, b)? } else { Empty };
        }
        Some(v)
    }
}
#[cfg(test)]
fn evaluate(rest: &str, fields: &Map) -> Option<Value> {
    evaluate_fields(rest, fields, &BTreeMap::new())
}
fn evaluate_fields(rest: &str, fields: &Map, computed: &BTreeMap<String, Value>) -> Option<Value> {
    if rest.len() > 4096 {
        return None;
    }
    let mut p = Parser {
        rest,
        fields,
        computed,
    };
    let v = p.expression(0, 0, true)?;
    p.rest.is_empty().then_some(v)
}
#[cfg(test)]
fn eval(rest: &str, fields: &Map) -> Option<f64> {
    evaluate(rest, fields)?.number()
}
#[cfg(test)]
fn update(formulas: &Map, fields: &mut Map) {
    compute(formulas, fields, BTreeMap::new())
}
pub fn update_task(formulas: &Map, t: &mut crate::tasks::Task) {
    if formulas.is_empty() {
        return;
    }
    let mut base = BTreeMap::new();
    for (key, value) in [
        ("Название", Text(t.name.clone())),
        (
            "Статус",
            Text(
                crate::tasks::STAGES
                    .get(t.stage)
                    .copied()
                    .unwrap_or_default()
                    .into(),
            ),
        ),
        (
            "Срок",
            if t.undated {
                Empty
            } else {
                Text(t.date.to_string())
            },
        ),
        ("id", Text(t.key.clone())),
    ] {
        if !t.fields.contains_key(key) && !formulas.contains_key(key) {
            base.insert(key.into(), value);
        }
    }
    compute(formulas, &mut t.fields, base)
}
fn compute(formulas: &Map, fields: &mut Map, mut computed: BTreeMap<String, Value>) {
    if formulas.is_empty() {
        return;
    }
    for name in formulas.keys() {
        fields.remove(name);
    }
    let mut pending: HashSet<_> = formulas.keys().collect();
    for _ in 0..40 {
        let count = pending.len();
        pending.retain(|name| {
            if let Some(v) = evaluate_fields(&formulas[*name], fields, &computed) {
                fields.insert((*name).clone(), v.render());
                computed.insert((*name).clone(), v);
                false
            } else {
                true
            }
        });
        if pending.is_empty() || pending.len() == count {
            break;
        }
    }
    for name in pending {
        fields.insert(name.clone(), "#Ошибка".into());
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn conditional_text() {
        let mut fields = Map::from([("Имя".into(), " Саша ".into()), ("Часы".into(), "3".into())]);
        let rules = Map::from([
            (
                "Ответ".into(),
                r#"if(prop("Часы")>2, "Привет, " + upper(trim(prop("Имя"))), 1/0)"#.into(),
            ),
            (
                "Условие".into(),
                r#"startsWith(prop("Ответ"),"Привет") && !empty(prop("Имя"))"#.into(),
            ),
        ]);
        update(&rules, &mut fields);
        assert_eq!(fields["Ответ"], "Привет, САША");
        assert_eq!(fields["Условие"], "true");
        for (src, val) in [
            ("false && 1/0", "false"),
            ("true || prop('x')", "true"),
            ("ifs(false, 2, true, 3, 4)", "3"),
            ("ifs(false, 2, false, 3, 4)", "4"),
            ("false?1/0:true?8:4", "8"),
            ("length('👋🏽')", "1"),
            ("if(false,prop('x'),4)", "4"),
            ("or(false,true,1/0)", "true"),
            ("and(false,1/0)", "false"),
            ("concat('a','b')", "ab"),
        ] {
            assert_eq!(evaluate(src, &fields).unwrap().render(), val, "{src}");
        }
        for src in [
            "repeat('aaa',65536)",
            "true ? 1 : (",
            "prop('x')",
            "if(true,3)",
            "1/0+2",
        ] {
            assert_eq!(evaluate(src, &fields), None);
        }
    }
    #[test]
    fn c7_numbers() {
        for (input, target) in [
            ("-2^2", -4.),
            ("2^3^2", 512.),
            ("2^-2", 0.25),
            ("round(-2.5)", -2.),
            ("round(137,-1)", 140.),
            ("round(1.235,2)", 1.24),
            ("median(6,1,7,3)", 4.5),
            ("median(3,5,1)", 3.),
            ("average(1,2,3)", 2.),
            ("sign(-0)", 0.),
            ("log2(8)+log10(10)", 4.),
            ("round(ln(e())+pi())", 4.),
            ("sum(pow(3,2),sqrt(16),cbrt(-8))", 11.),
            ("divide(add(6,2),multiply(2,2))", 2.),
        ] {
            assert_eq!(eval(input, &Map::new()), Some(target), "{input}");
        }
    }
    #[test]
    fn c7_errors() {
        for input in [
            "sqrt(-1)",
            "mean()",
            "divide(3,0)",
            "median(3,)",
            "ln(0)",
            "pow(3)",
            "pi(0)",
            "log2(-1)",
            "2^",
        ] {
            assert_eq!(eval(input, &Map::new()), None, "{input}");
        }
    }
    #[test]
    fn task_columns_and_types() {
        let mut t = crate::tasks::Tracker::new(true).tasks.remove(0);
        t.name = "Проверка".into();
        t.undated = true;
        let rules = Map::from([
            ("Код".into(), "padStart(3,3,'0')".into()),
            (
                "Вывод".into(),
                "prop('Код') + ' ' + slice(prop('Название'),0,-1)".into(),
            ),
            ("Без срока".into(), "empty(prop('Срок'))".into()),
        ]);
        update_task(&rules, &mut t);
        assert_eq!(t.fields["Вывод"], "003 Проверк");
        assert_eq!(t.fields["Без срока"], "true");
        assert!(!t.fields.contains_key("Название"));
        assert_eq!(evaluate("repeat('x',-1)", &Map::new()), None);
    }
    #[test]
    fn chain() {
        let mut f = Map::from([("Цена".into(), "2,5".into())]);
        let rules = Map::from([
            ("A".into(), "round(prop(\"Б\") + 1.1)".into()),
            ("Б".into(), "prop(\"Цена\") * (1+2)".into()),
            ("Цикл".into(), "prop(\"Цикл\")".into()),
        ]);
        update(&rules, &mut f);
        assert_eq!(f["A"], "9");
        assert_eq!(f["Б"], "7.5");
        assert_eq!(f["Цикл"], "#Ошибка");
        assert_eq!(eval("1/0", &f), None);
        assert_eq!(eval(&"-".repeat(200), &f), None);
    }
}
