// Presentation model for the Windows shell. No XAML handles cross the ABI.
#[repr(C)]
pub struct Strip {
    slots: i32,
    first: i32,
    slot: f64,
    width: f64,
    min: f64,
    max: f64,
}

#[unsafe(no_mangle)]
pub extern "C" fn shell_strip_v1(
    width: f64,
    controls: f64,
    count: i32,
    selected: i32,
    start: i32,
) -> Strip {
    let budget = (width - controls - 84.).max(112.);
    let overflow = f64::from(count) * 112. > budget;
    let available = (budget - if overflow { 80. } else { 0. }).max(112.);
    let slots = (available / 112.).floor() as i32;
    let slot = if overflow {
        (available / f64::from(slots)).floor().min(260.)
    } else {
        0.
    };
    let max = if overflow {
        slot
    } else if count > 0 {
        (available / f64::from(count)).floor().clamp(112., 260.)
    } else {
        260.
    };
    let mut first = start.clamp(0, count.saturating_sub(slots).max(0));
    if (0..count).contains(&selected) {
        first = first.clamp((selected - slots + 1).max(0), selected);
    }
    Strip {
        slots,
        first,
        slot,
        width: if overflow {
            slot * f64::from(slots)
        } else {
            available
        },
        min: if overflow { slot } else { max.min(140.) },
        max,
    }
}

// One destination byte per command, in order: collapse, search, templates,
// trash, network, settings, profile. 0=rail, 1=header, 2=find, 3=tools, 4=account.
#[unsafe(no_mangle)]
pub extern "C" fn shell_navigation_v1(compact: u32) -> u64 {
    if compact != 0 {
        0
    } else {
        u64::from_le_bytes([1, 2, 3, 3, 3, 3, 4, 0])
    }
}

#[repr(C)]
pub struct Plate {
    colors: [u32; 5],
}

#[unsafe(no_mangle)]
pub extern "C" fn shell_plate_v1(argb: u32, kind: u32) -> Plate {
    let [a, r, g, b] = argb.to_be_bytes();
    let top = if r < 100 { 26 } else { 20 };
    let levels: [i16; 5] = match kind {
        1 => [10, 5, 0, -6, -20], // primary
        2 => [6, 2, 0, -2, -8],   // broad card
        3 => [-18, -8, -3, 0, 6], // pressed
        _ => [top, top / 2, 0, -10, -32],
    };
    Plate {
        colors: levels.map(|d| {
            let shift = |v: u8| (i16::from(v) + d).clamp(0, 255) as u8;
            u32::from_be_bytes([a, shift(r), shift(g), shift(b)])
        }),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn tab_strip_never_slices_a_slot() {
        for width in (480..4200).step_by(13) {
            for n in 1..100 {
                for selected in [0, n / 2, n - 1] {
                    let s = shell_strip_v1(width as f64, 204., n, selected, 12);
                    assert!(s.first <= selected && selected < s.first + s.slots);
                    assert!(s.min >= 112. && s.max <= 260. && s.min <= s.max);
                    if s.slot > 0. {
                        assert_eq!(s.width, s.slot * f64::from(s.slots));
                    }
                }
            }
        }
    }
    #[test]
    fn palette_preserves_alpha_and_center() {
        for c in [0x00ffffff, 0xff000000, 0xd632251b, 0xfffaf7f1] {
            for kind in 0..4 {
                let p = shell_plate_v1(c, kind);
                assert!(p.colors.iter().all(|v| v >> 24 == c >> 24));
                if kind != 3 {
                    assert_eq!(p.colors[2], c);
                }
            }
        }
    }
}

#[repr(C)]
pub struct Toolbar {
    level: i32,
    visible: i32,
    menu: i32,
    last: i32,
    width: f64,
}

// Full labels → search icon → tools as icons → overflow → menu → two rows.
// Prefix sums avoid repeated allocations for each possible number of tabs.
fn arrange(tabs: &[f64], selected: usize, tools: &[f64], m: [f64; 10]) -> Toolbar {
    let [
        avail,
        add,
        more,
        search,
        collapsed,
        icon,
        actions,
        create,
        gap,
        group,
    ] = m;
    let n = tabs.len();
    let mut prefix = Vec::with_capacity(n + 1);
    prefix.push(0.);
    for &w in tabs {
        prefix.push(prefix.last().unwrap() + w);
    }
    let left = |k: usize| {
        let last = if selected >= k && selected < n {
            selected
        } else {
            k.saturating_sub(1)
        };
        let base = if k == 0 {
            0.
        } else {
            prefix[k - 1] + tabs[last]
        };
        let parts = k + usize::from(k < n) + usize::from(add > 0.);
        (
            base + if k < n { more } else { 0. } + add + gap * parts.saturating_sub(1) as f64,
            last as i32,
        )
    };
    let right = |level: i32| {
        let menu = level == 4 && !tools.is_empty();
        let tools_width = if menu {
            actions
        } else if level >= 2 {
            icon * tools.len() as f64
        } else {
            tools.iter().sum()
        };
        let gaps = if menu { 1 } else { tools.len() } + usize::from(create > 0.);
        (if level == 0 { search } else { collapsed }) + tools_width + create + gap * gaps as f64
    };
    for level in 0..=5 {
        let menu = level == 4 || level == 5 && right(2) > avail;
        let r = right(if menu { 4 } else { level });
        let minimum = if level < 3 { n } else { n.min(1) };
        for k in (minimum..=n).rev() {
            let (l, last) = left(k);
            let width = if level == 5 { l.max(r) } else { l + group + r };
            if width <= avail || level == 5 && (l <= avail || k == minimum) {
                return Toolbar {
                    level,
                    visible: k as i32,
                    menu: menu as i32,
                    last,
                    width,
                };
            }
        }
    }
    unreachable!()
}

/// # Safety
/// Caller pins the width arrays and the ten metrics until this call returns.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn shell_toolbar_v1(
    tabs: *const f64,
    n: u32,
    selected: i32,
    tools: *const f64,
    count: u32,
    metrics: *const [f64; 10],
) -> Toolbar {
    let widths = |p: *const f64, len: u32| {
        if len == 0 || p.is_null() {
            &[][..]
        } else {
            unsafe { std::slice::from_raw_parts(p, len as usize) }
        }
    };
    arrange(
        widths(tabs, n),
        selected as usize,
        widths(tools, count),
        unsafe { *metrics },
    )
}

#[test]
fn toolbar_keeps_selected_view() {
    for w in 100..1400 {
        let plan = arrange(
            &[120., 150., 160., 80.],
            3,
            &[65., 70., 100.],
            [w as f64, 32., 48., 200., 32., 32., 32., 80., 4., 12.],
        );
        assert_eq!(plan.last, 3);
        assert!(plan.level == 5 || plan.width <= w as f64);
        if w > 1100 {
            assert_eq!(plan.level, 0);
        }
    }
}
