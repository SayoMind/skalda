//! Numeric subset of C7 expressions. Parse a bounded grammar without executing code.
use std::collections::{BTreeMap, HashSet};
type Map = BTreeMap<String, String>;
struct Parser<'a> {
    rest: &'a str,
    fields: &'a Map,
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
    fn expression(&mut self, min: u8, depth: usize) -> Option<f64> {
        if depth > 40 {
            return None;
        }
        let mut v = if self.eat("-") {
            -self.expression(3, depth + 1)?
        } else if self.eat("(") {
            let a = self.expression(0, depth + 1)?;
            self.eat(")").then_some(a)?
        } else if self.eat("prop") {
            if !self.eat("(") || !self.eat("\"") {
                return None;
            }
            let (key, after) = self.rest.split_once('"')?;
            self.rest = after;
            if !self.eat(")") {
                return None;
            }
            let s = self.fields.get(key)?.trim();
            match s {
                "true" => 1.,
                "false" => 0.,
                _ => s.replace(',', ".").parse::<f64>().ok()?,
            }
        } else if self.rest.starts_with(|c: char| c.is_ascii_alphabetic()) {
            let i = self.rest.find('(')?;
            let name = self.rest[..i].trim();
            self.rest = &self.rest[i + 1..];
            let a = self.expression(0, depth + 1)?;
            let b = if self.eat(",") {
                Some(self.expression(0, depth + 1)?)
            } else {
                None
            };
            if !self.eat(")") {
                return None;
            }
            match (name, b) {
                ("round", None) => a.round(),
                ("floor", None) => a.floor(),
                ("ceil", None) => a.ceil(),
                ("abs", None) => a.abs(),
                ("min", Some(b)) => a.min(b),
                ("max", Some(b)) => a.max(b),
                _ => return None,
            }
        } else {
            let n = self
                .rest
                .bytes()
                .take_while(|b| b.is_ascii_digit() || *b == b'.')
                .count();
            let f = self.rest[..n].parse().ok()?;
            self.rest = &self.rest[n..];
            f
        };
        loop {
            self.rest = self.rest.trim_start();
            let op = self.rest.as_bytes().first().copied().unwrap_or_default();
            let p = match op {
                b'+' | b'-' => 1,
                b'*' | b'/' | b'%' => 2,
                _ => break,
            };
            if p < min {
                break;
            }
            self.rest = &self.rest[1..];
            let b = self.expression(p + 1, depth + 1)?;
            v = match op {
                b'+' => v + b,
                b'-' => v - b,
                b'*' => v * b,
                b'/' => v / b,
                _ => v % b,
            };
        }
        v.is_finite().then_some(v)
    }
}
fn eval(rest: &str, fields: &Map) -> Option<f64> {
    if rest.len() > 4096 {
        return None;
    }
    let mut p = Parser { rest, fields };
    let v = p.expression(0, 0)?;
    p.rest.is_empty().then_some(v)
}
pub fn update(formulas: &Map, fields: &mut Map) {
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
            if let Some(v) = eval(&formulas[*name], fields) {
                fields.insert((*name).clone(), v.to_string());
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
