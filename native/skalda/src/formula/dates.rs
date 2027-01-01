use super::*;
use chrono::{
    DateTime, Datelike, Local, Months, NaiveDate, NaiveDateTime as Time, TimeDelta, Timelike,
};
#[derive(Clone, Copy, Debug)]
pub(super) struct Range {
    pub start: Time,
    end: Option<Time>,
    timed: bool,
}
impl PartialEq for Range {
    fn eq(&self, other: &Self) -> bool {
        self.start == other.start && self.end == other.end
    }
}
impl Range {
    fn single(start: Time, timed: bool) -> Option<Self> {
        (1..=9999).contains(&start.year()).then_some(Self {
            start,
            end: None,
            timed,
        })
    }
    pub fn day(d: NaiveDate) -> Option<Self> {
        Self::single(d.and_hms_opt(0, 0, 0)?, false)
    }
    pub fn render(self) -> String {
        let fmt = if self.timed {
            "%Y-%m-%dT%H:%M"
        } else {
            "%Y-%m-%d"
        };
        let mut s = self.start.format(fmt).to_string();
        if let Some(end) = self.end {
            s.push_str(" → ");
            s.push_str(&end.format(fmt).to_string())
        }
        s
    }
    fn parse(s: &str) -> Option<Self> {
        let s = s.trim();
        for fmt in [
            "%Y-%m-%d",
            "%Y/%m/%d",
            "%d.%m.%Y",
            "%m/%d/%Y",
            "%B %e, %Y",
            "%b %e, %Y",
            "%e %B %Y",
        ] {
            if let Ok(d) = NaiveDate::parse_from_str(s, fmt) {
                return Self::day(d);
            }
        }
        for fmt in [
            "%Y-%m-%dT%H:%M",
            "%Y-%m-%dT%H:%M:%S%.f",
            "%Y-%m-%d %H:%M",
            "%Y-%m-%d %H:%M:%S",
        ] {
            if let Ok(d) = Time::parse_from_str(s, fmt) {
                return Self::single(d, true);
            }
        }
        let d = DateTime::parse_from_rfc3339(s)
            .ok()?
            .with_timezone(&Local)
            .naive_local();
        Self::single(d, d.time() != chrono::NaiveTime::MIN)
    }
}
fn date(x: &Value) -> Option<Range> {
    match x {
        Date(d) => Some(*d),
        Text(s) => Range::parse(s),
        _ => None,
    }
}
enum Unit {
    Months(i32),
    Millis(i64),
}
impl Unit {
    fn parse(unit: &str) -> Option<Self> {
        let u = unit.trim().to_ascii_lowercase();
        Some(match u.strip_suffix('s').unwrap_or(&u) {
            "year" => Self::Months(12),
            "quarter" => Self::Months(3),
            "month" => Self::Months(1),
            "week" => Self::Millis(604800000),
            "day" => Self::Millis(86400000),
            "hour" => Self::Millis(3600000),
            "minute" => Self::Millis(60000),
            "second" => Self::Millis(1000),
            "millisecond" => Self::Millis(1),
            _ => return None,
        })
    }
    fn shift(&self, d: Time, n: f64) -> Option<Time> {
        let out = match self {
            Self::Months(f) => {
                let count = (n as i32).checked_mul(*f)?;
                let m = Months::new(count.unsigned_abs());
                if count < 0 {
                    d.checked_sub_months(m)?
                } else {
                    d.checked_add_months(m)?
                }
            }
            Self::Millis(f) => {
                let seconds = n * (*f as f64 / 1000.);
                let delta = TimeDelta::try_seconds(seconds as i64)?.checked_add(
                    &TimeDelta::nanoseconds((seconds.fract() * 1e9).round() as i64),
                )?;
                d.checked_add_signed(delta)?
            }
        };
        (1..=9999).contains(&out.year()).then_some(out)
    }
    fn between(&self, a: Time, b: Time) -> Option<i64> {
        Some(match self {
            Self::Millis(f) => (a - b).num_milliseconds() / f,
            Self::Months(f) => {
                let mut months = (a.year() - b.year()) * 12 + a.month() as i32 - b.month() as i32;
                let anchor = Self::Months(1).shift(b, months.into())?;
                if months > 0 && anchor > a {
                    months -= 1
                } else if months < 0 && anchor < a {
                    months += 1
                }
                (months / f) as i64
            }
        })
    }
}
fn format(d: Time, mut fmt: &str) -> Option<String> {
    let mut out = String::new();
    const TOKENS: [(&str, &str); 21] = [
        ("YYYY", "%Y"),
        ("YY", "%y"),
        ("MMMM", "%B"),
        ("MMM", "%b"),
        ("MM", "%m"),
        ("M", "%-m"),
        ("Do", ""),
        ("DD", "%d"),
        ("D", "%-d"),
        ("dddd", "%A"),
        ("ddd", "%a"),
        ("HH", "%H"),
        ("H", "%-H"),
        ("hh", "%I"),
        ("h", "%-I"),
        ("mm", "%M"),
        ("m", "%-M"),
        ("ss", "%S"),
        ("s", "%-S"),
        ("A", "%p"),
        ("a", "%P"),
    ];
    while !fmt.is_empty() {
        if let Some(rest) = fmt.strip_prefix('[') {
            let (lit, next) = rest.split_once(']').unwrap_or((rest, ""));
            out.push_str(lit);
            fmt = next;
        } else if let Some(&(tok, spec)) = TOKENS.iter().find(|(t, _)| fmt.starts_with(t)) {
            if tok == "Do" {
                let n = d.day();
                let suffix = match n {
                    11..=13 => "th",
                    _ => match n % 10 {
                        1 => "st",
                        2 => "nd",
                        3 => "rd",
                        _ => "th",
                    },
                };
                out.push_str(&format!("{n}{suffix}"))
            } else {
                out.push_str(&d.format(spec).to_string())
            }
            fmt = &fmt[tok.len()..]
        } else {
            let c = fmt.chars().next()?;
            out.push(c);
            fmt = &fmt[c.len_utf8()..]
        }
        if out.len() > 65536 {
            return None;
        }
    }
    Some(out)
}
pub(super) fn call(name: &str, args: &[Value]) -> Option<Value> {
    Some(match (name, args) {
        ("today", []) => Date(Range::day(Local::now().date_naive())?),
        ("now", []) => Date(Range::single(
            Local::now()
                .naive_local()
                .with_second(0)?
                .with_nanosecond(0)?,
            true,
        )?),
        ("parseDate", [x]) => Date(Range::parse(&x.render())?),
        ("fromTimestamp", [x]) => {
            let n = x.number()?;
            if !(-62135596800000.0..=253402300799999.0).contains(&n) {
                return None;
            }
            Date(Range::single(
                DateTime::from_timestamp_millis(n as i64)?.naive_utc(),
                true,
            )?)
        }
        ("dateRange", [a, b]) => {
            let mut r = date(a)?;
            let e = date(b)?;
            r.end = Some(e.end.unwrap_or(e.start));
            r.timed |= e.timed;
            Date(r)
        }
        ("dateStart" | "start" | "dateEnd" | "end", [x]) => {
            let r = date(x)?;
            Date(Range::single(
                if matches!(name, "start" | "dateStart") {
                    r.start
                } else {
                    r.end.unwrap_or(r.start)
                },
                r.timed,
            )?)
        }
        ("dateAdd" | "dateSubtract", [x, n, u]) => {
            let mut r = date(x)?;
            let unit = u.render();
            let f = Unit::parse(&unit)?;
            let amount = n.number()? * if name == "dateSubtract" { -1. } else { 1. };
            r.start = f.shift(r.start, amount)?;
            if let Some(e) = r.end {
                r.end = Some(f.shift(e, amount)?)
            }
            r.timed |= ["hour", "minute", "second"]
                .iter()
                .any(|s| unit.starts_with(s));
            Date(r)
        }
        ("dateBetween", [a, b, u]) => {
            Number(Unit::parse(&u.render())?.between(date(a)?.start, date(b)?.start)? as f64)
        }
        ("formatDate", [x] | [x, _]) => Text(format(
            date(x)?.start,
            &args
                .get(1)
                .map(Value::render)
                .unwrap_or_else(|| "MMMM D, YYYY".into()),
        )?),
        (_, [x]) => {
            let d = date(x)?.start;
            Number(match name {
                "year" => d.year() as i64,
                "month" => d.month().into(),
                "date" => d.day().into(),
                "day" => d.weekday().number_from_monday().into(),
                "hour" => d.hour().into(),
                "minute" => d.minute().into(),
                "week" => d.iso_week().week().into(),
                "timestamp" => d.and_utc().timestamp_millis(),
                _ => return None,
            } as f64)
        }
        _ => return None,
    })
}
