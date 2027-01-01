use super::*;
use std::cmp::Ordering;

impl Value {
    pub(super) fn list(&self) -> Option<&[Self]> {
        match self {
            List(xs) => Some(xs),
            Empty => Some(&[]),
            _ => None,
        }
    }
    pub(super) fn weight(&self) -> usize {
        match self {
            List(xs) => 1 + xs.iter().map(|x| x.weight() + 2).sum::<usize>(),
            Text(t) => 1 + t.len(),
            _ => 32,
        }
    }
    fn key(&self) -> &Self {
        if let List(xs) = self {
            xs.first().unwrap_or(&Empty)
        } else {
            self
        }
    }
    fn rank(&self) -> u8 {
        match self {
            Bool(_) => 0,
            Number(_) => 1,
            Text(_) => 2,
            Date(_) => 3,
            List(_) => 5,
            Empty => 9,
        }
    }
    fn order(&self, other: &Self) -> Ordering {
        match (self.key(), other.key()) {
            (Text(a), Text(b)) => a.to_lowercase().cmp(&b.to_lowercase()),
            (Number(a), Number(b)) => a.total_cmp(b),
            (Bool(a), Bool(b)) => a.cmp(b),
            (Date(a), Date(b)) => a.start.cmp(&b.start),
            (a, b) => a.rank().cmp(&b.rank()),
        }
    }
}

pub(super) fn simple(name: &str, args: &[Value]) -> Option<Value> {
    let x = args.first()?.list()?;
    Some(match (name, args) {
        ("join", [_] | [_, _]) => {
            let sep = args.get(1).map(Value::render).unwrap_or_default();
            if sep.len().checked_mul(x.len().saturating_sub(1))? > 65536 {
                return None;
            }
            Text(x.iter().map(Value::render).collect::<Vec<_>>().join(&sep))
        }
        ("first", [_]) => x.first().cloned().unwrap_or(Empty),
        ("last", [_]) => x.last().cloned().unwrap_or(Empty),
        ("at", [_, i]) => {
            let mut n = i.number()? as i64;
            if n < 0 {
                n += x.len() as i64
            }
            x.get(n as usize).cloned().unwrap_or(Empty)
        }
        ("sort", [_]) => {
            let mut v = x.to_vec();
            v.sort_by(Value::order);
            List(v)
        }
        ("reverse", [_]) => List(x.iter().rev().cloned().collect()),
        ("unique", [_]) => {
            let mut v = vec![];
            for item in x {
                if !v.contains(item) {
                    v.push(item.clone())
                }
            }
            List(v)
        }
        ("flat", [_]) => List(
            x.iter()
                .flat_map(|v| match v {
                    List(xs) => xs.as_slice(),
                    _ => std::slice::from_ref(v),
                })
                .cloned()
                .collect(),
        ),
        _ => return None,
    })
}

impl<'a> Parser<'a> {
    pub(super) fn ident(&mut self) -> Option<&'a str> {
        self.rest = self.rest.trim_start();
        let count = self
            .rest
            .chars()
            .take_while(|c| c.is_alphanumeric() || *c == '_')
            .map(char::len_utf8)
            .sum();
        let (id, rest) = self.rest.split_at(count);
        self.rest = rest;
        (!id.is_empty() && !id.starts_with(|c: char| c.is_numeric())).then_some(id)
    }
    pub(super) fn bindings(&mut self, name: &str, depth: usize, run: bool) -> Option<Value> {
        let len = self.vars.len();
        loop {
            let key = self.ident()?;
            if matches!(key, "true" | "false" | "null" | "current" | "index") || !self.eat(",") {
                return None;
            }
            let v = self.expression(0, depth + 1, run)?;
            self.spend(v.weight())?;
            self.vars.push((key, v));
            if !self.eat(",") {
                return None;
            }
            if name == "let" {
                break;
            }
            let rest = self.rest;
            let more = self.ident().is_some() && self.eat(",");
            self.rest = rest;
            if !more {
                break;
            }
        }
        let out = self.expression(0, depth + 1, run)?;
        self.vars.truncate(len);
        self.eat(")").then_some(out)
    }
    pub(super) fn apply(
        &mut self,
        name: &str,
        depth: usize,
        run: bool,
        receiver: Option<Value>,
    ) -> Option<Value> {
        let needs_separator = receiver.is_none();
        let input = match receiver {
            Some(x) => x,
            None => self.expression(0, depth + 1, run)?,
        };
        if name == "sort" && self.eat(")") {
            return if run {
                simple(name, &[input])
            } else {
                Some(Empty)
            };
        }
        if needs_separator && !self.eat(",") {
            return None;
        }
        let body = self.rest;
        let values = if run { input.list()? } else { &[] };
        if values.is_empty() {
            self.expression(0, depth + 1, false)?;
        }
        let mut pairs = Vec::new();
        let mut count = 0;
        let mut found = None;
        for (i, v) in values.iter().enumerate() {
            self.rest = body;
            self.vars.push(("current", v.clone()));
            self.vars.push(("index", Number(i as f64)));
            let result = self.expression(0, depth + 1, true)?;
            self.vars.truncate(self.vars.len() - 2);
            self.spend(result.weight())?;
            let yes = result.truth();
            match name {
                "map" => pairs.push((Empty, result)),
                "sort" => pairs.push((result, v.clone())),
                "filter" if yes => pairs.push((Empty, v.clone())),
                "count" if yes => count += 1,
                "every" if !yes => {
                    found = Some(Bool(false));
                    break;
                }
                "some" | "find" | "findIndex" if yes => {
                    found = Some(match name {
                        "some" => Bool(true),
                        "find" => v.clone(),
                        _ => Number(i as f64),
                    });
                    break;
                }
                _ => {}
            }
        }
        if !self.eat(")") {
            return None;
        }
        if name == "sort" {
            pairs.sort_by(|a, b| a.0.order(&b.0))
        }
        found.or_else(|| match name {
            "find" => Some(Empty),
            "findIndex" => Some(Number(-1.)),
            "count" => Some(Number(count as f64)),
            "every" | "some" => Some(Bool(name == "every")),
            _ => List(pairs.into_iter().map(|p| p.1).collect()).checked(),
        })
    }
}
