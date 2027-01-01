use super::*;
use std::{cell::RefCell, collections::VecDeque, rc::Rc};
type Patterns = VecDeque<(String, Option<Rc<regex::Regex>>)>;
thread_local! {static PATTERNS:RefCell<Patterns>=const {RefCell::new(VecDeque::new())};}
// The same expression is evaluated for every row, including invalid patterns.
fn compiled(pattern: String) -> Option<Rc<regex::Regex>> {
    PATTERNS.with_borrow_mut(|cache| {
        if let Some((_, rx)) = cache.iter().find(|(key, _)| *key == pattern) {
            return rx.clone();
        }
        let rx = regex::RegexBuilder::new(&pattern)
            .size_limit(1024 * 1024)
            .dfa_size_limit(1024 * 1024)
            .build()
            .ok()
            .map(Rc::new);
        if cache.len() >= 8 {
            cache.pop_front();
        }
        cache.push_back((pattern, rx.clone()));
        rx
    })
}
// Bound pattern compilation, matches and expansion separately. A short
// replacement like $1 can expand to the full input on every match.
pub(super) fn call(name: &str, args: &[Value]) -> Option<Value> {
    let [source, pattern, rest @ ..] = args else {
        return None;
    };
    let source = source.render();
    let pattern = pattern.render();
    if pattern.len() > 1024 || source.len() > 16384 {
        return None;
    }
    let rx = compiled(pattern)?;
    match (name, rest) {
        ("test", []) => Some(Bool(rx.is_match(&source))),
        ("match", []) => {
            let xs = rx
                .find_iter(&source)
                .take(4097)
                .map(|m| Text(m.as_str().into()))
                .collect();
            List(xs).checked()
        }
        ("replace" | "replaceAll", [replacement]) => {
            let template = replacement.render().replace("$&", "${0}");
            let mut out = String::new();
            let mut end = 0;
            for caps in rx.captures_iter(&source) {
                let m = caps.get(0)?;
                out.push_str(&source[end..m.start()]);
                if template.matches('$').count().saturating_mul(m.len()) > 262144 {
                    return None;
                }
                caps.expand(&template, &mut out);
                if out.len() > 65536 {
                    return None;
                }
                end = m.end();
                if name == "replace" {
                    break;
                }
            }
            out.push_str(&source[end..]);
            Text(out).checked()
        }
        _ => None,
    }
}
