//! Rasterize the Windows font's layered COLR v0 outlines at the display scale.
//! The font is read once, only when a page asks for an emoji.
use ab_glyph_rasterizer::{Point, Rasterizer, point};
use eframe::egui::*;
use std::sync::LazyLock;
use ttf_parser::{Face, GlyphId, OutlineBuilder, Tag};
static FONT: LazyLock<Vec<u8>> = LazyLock::new(|| {
    std::env::var_os("WINDIR")
        .and_then(|d| std::fs::read(std::path::PathBuf::from(d).join("Fonts/seguiemj.ttf")).ok())
        .unwrap_or_default()
});
struct Pen {
    r: Rasterizer,
    last: Point,
    start: Point,
    k: f32,
    x: f32,
    y: f32,
}
impl Pen {
    fn at(&self, x: f32, y: f32) -> Point {
        point((x - self.x) * self.k, (self.y - y) * self.k)
    }
}
impl OutlineBuilder for Pen {
    fn move_to(&mut self, x: f32, y: f32) {
        self.start = self.at(x, y);
        self.last = self.start
    }
    fn line_to(&mut self, x: f32, y: f32) {
        let p = self.at(x, y);
        self.r.draw_line(self.last, p);
        self.last = p
    }
    fn quad_to(&mut self, x: f32, y: f32, u: f32, v: f32) {
        let p = self.at(u, v);
        self.r.draw_quad(self.last, self.at(x, y), p);
        self.last = p
    }
    fn curve_to(&mut self, x: f32, y: f32, u: f32, v: f32, a: f32, b: f32) {
        let p = self.at(a, b);
        self.r
            .draw_cubic(self.last, self.at(x, y), self.at(u, v), p);
        self.last = p
    }
    fn close(&mut self) {
        self.r.draw_line(self.last, self.start);
        self.last = self.start
    }
}
fn word(buf: &[u8], i: usize) -> Option<usize> {
    Some(u16::from_be_bytes(buf.get(i..i + 2)?.try_into().ok()?) as usize)
}
fn offset(buf: &[u8], i: usize) -> Option<usize> {
    Some(u32::from_be_bytes(buf.get(i..i + 4)?.try_into().ok()?) as usize)
}
fn raster(c: char, n: usize) -> Option<ColorImage> {
    let f = Face::parse(&FONT, 0).ok()?;
    let id = f.glyph_index(c)?.0 as usize;
    let colr = f.raw_face().table(Tag::from_bytes(b"COLR"))?;
    let pal = f.raw_face().table(Tag::from_bytes(b"CPAL"))?;
    let base = offset(colr, 4)?;
    let rec = (0..word(colr, 2)?)
        .map(|i| base + i * 6)
        .find(|&i| word(colr, i) == Some(id))?;
    let start = offset(colr, 8)? + 4 * word(colr, rec + 2)?;
    let palette = offset(pal, 8)? + 4 * word(pal, 12)?;
    let mut layers = Vec::new();
    let mut bounds = Rect::NOTHING;
    for i in 0..word(colr, rec + 4)? {
        let k = start + 4 * i;
        let gid = GlyphId(word(colr, k)? as u16);
        let Some(bb) = f.glyph_bounding_box(gid) else {
            continue;
        };
        bounds.extend_with(pos2(bb.x_min as f32, bb.y_min as f32));
        bounds.extend_with(pos2(bb.x_max as f32, bb.y_max as f32));
        let j = palette + word(colr, k + 2)? * 4;
        let &[b, g, r, a] = pal.get(j..j + 4)? else {
            return None;
        };
        layers.push((gid, [r, g, b, a]));
    }
    if !bounds.is_positive() {
        return None;
    }
    let k = (n - 2) as f32 / bounds.size().max_elem();
    let h = n as f32 * 0.5 / k;
    let mut pen = Pen {
        r: Rasterizer::new(n, n),
        last: point(0., 0.),
        start: point(0., 0.),
        x: bounds.center().x - h,
        y: bounds.center().y + h,
        k,
    };
    let mut pixels = vec![Color32::TRANSPARENT; n * n];
    for (gid, [r, g, b, a]) in layers {
        pen.r.clear();
        f.outline_glyph(gid, &mut pen)?;
        pen.r.for_each_pixel(|i, v| {
            if v > 0. {
                let top = Color32::from_rgba_unmultiplied(r, g, b, (a as f32 * v.min(1.)) as u8);
                pixels[i] = pixels[i].gamma_multiply(1. - top.a() as f32 / 255.) + top;
            }
        });
    }
    Some(ColorImage::new([n, n], pixels))
}
pub fn paint(p: &Painter, b: Rect, c: char, s: crate::Skin) {
    let n = (b.width() * p.pixels_per_point() * 2.)
        .ceil()
        .clamp(48., 512.) as usize;
    let key = Id::new(("emoji", c, n));
    let tex = p
        .ctx()
        .data(|d| d.get_temp::<Option<TextureHandle>>(key))
        .unwrap_or_else(|| {
            let result = raster(c, n).map(|img| {
                p.ctx()
                    .load_texture(c.to_string(), img, TextureOptions::LINEAR)
            });
            p.ctx().data_mut(|d| d.insert_temp(key, result.clone()));
            result
        });
    if let Some(t) = tex {
        p.image(t.id(), b, crate::r(0., 0., 1., 1.), Color32::WHITE);
    } else {
        crate::draw_icon(p, b.center(), crate::Icon::Doc, s.accent, false)
    }
}
#[test]
fn windows_color_glyphs() {
    if !FONT.is_empty() {
        for c in ['👋', '🌿', '📋', '🌸'] {
            assert!(raster(c, 80).is_some(), "{c}");
        }
    }
}
