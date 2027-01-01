use crate::{model::Page, skin::*};
use eframe::egui::*;
use serde::{Deserialize, Serialize};
use std::{
    fs,
    io::{self, Read, Write},
    path::{Path, PathBuf},
};
#[derive(Clone, Serialize, Deserialize)]
pub struct Asset {
    key: String,
    pub name: String,
    size: u64,
}
impl Asset {
    pub fn image(&self) -> bool {
        matches!(
            self.key.rsplit('.').next(),
            Some("jpg" | "jpeg" | "png" | "webp" | "gif")
        )
    }
    fn path(&self, book: &Path) -> Option<PathBuf> {
        let (id, ext) = self.key.split_once('.')?;
        if id.is_empty() || !id.bytes().all(|b| b.is_ascii_digit()) || !supported(ext) {
            return None;
        }
        Some(book.parent()?.join("Files").join(&self.key))
    }
    pub fn store(file: &Path, book: &Path) -> io::Result<Self> {
        let ext = file
            .extension()
            .unwrap_or_default()
            .to_string_lossy()
            .to_ascii_lowercase();
        let source = fs::File::open(file)?;
        let size = source.metadata()?.len();
        if size > 128 * 1024 * 1024 {
            return Err(io::Error::other("Вложение больше 128 МиБ"));
        }
        let key = format!(
            "{}.{}",
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .unwrap_or_default()
                .as_nanos(),
            ext
        );
        let asset = Asset {
            key,
            name: file
                .file_name()
                .unwrap_or_default()
                .to_string_lossy()
                .into(),
            size,
        };
        let path = asset
            .path(book)
            .ok_or_else(|| io::Error::other("Недопустимый формат"))?;
        fs::create_dir_all(path.parent().unwrap())?;
        let mut out = fs::File::create_new(&path)?;
        if io::copy(&mut source.take(size), &mut out)? != size {
            return Err(io::Error::other("Файл изменился при копировании"));
        }
        out.flush()?;
        out.sync_all()?;
        Ok(asset)
    }
}
pub fn supported(ext: &str) -> bool {
    matches!(
        ext,
        "jpg"
            | "jpeg"
            | "png"
            | "gif"
            | "webp"
            | "pdf"
            | "docx"
            | "pptx"
            | "mp3"
            | "mp4"
            | "wav"
            | "ogg"
            | "webm"
    )
}
#[derive(Default)]
pub struct Cache(Vec<(String, Option<TextureHandle>)>);
impl Cache {
    fn get(&mut self, ctx: &Context, file: &Asset, path: &Path) -> Option<TextureHandle> {
        if let Some(i) = self.0.iter().position(|(key, _)| key == &file.key) {
            return self.0[i].1.clone();
        }
        let img = (|| {
            let mut reader = image::ImageReader::open(file.path(path)?)
                .ok()?
                .with_guessed_format()
                .ok()?;
            let mut limits = image::Limits::default();
            limits.max_image_width = Some(16384);
            limits.max_image_height = Some(16384);
            limits.max_alloc = Some(256 * 1024 * 1024);
            reader.limits(limits);
            let mut img = reader.decode().ok()?;
            let max = ctx.input(|i| i.max_texture_side).min(3072) as u32;
            if img.width() > max || img.height() > max {
                img = img.thumbnail(max, max)
            }
            let pixels = ColorImage::from_rgba_unmultiplied(
                [img.width() as usize, img.height() as usize],
                img.to_rgba8().as_raw(),
            );
            Some(ctx.load_texture(file.key.clone(), pixels, TextureOptions::LINEAR))
        })();
        if self.0.len() >= 4 {
            self.0.remove(0);
        }
        self.0.push((file.key.clone(), img.clone()));
        img
    }
    pub fn cover(&mut self, ctx: &Context, page: &Page, path: &Path) -> Option<TextureHandle> {
        let file = page.assets.get(page.photo?)?;
        if file.image() {
            self.get(ctx, file, path)
        } else {
            None
        }
    }
    pub fn cards(&mut self, ui: &mut Ui, s: Skin, page: &mut Page, path: &Path) -> bool {
        let mut remove = None;
        let mut changed = false;
        for (i, file) in page.assets.iter().enumerate() {
            let b = ui.allocate_space(vec2(ui.available_width(), 44.)).1;

            ui.painter().rect_filled(b, 9, s.plate);
            let image = file.image();
            let key = ui.make_persistent_id(("preview", &file.key));
            let mut show = ui
                .data(|d| d.get_temp::<bool>(key))
                .unwrap_or(i == 0 && page.photo != Some(i));
            let x = b.right() - if image { 254. } else { 146. };
            let indent = if image { 44. } else { 12. };
            if image
                && s.button(
                    ui,
                    r(b.left() + 4., b.top() + 5., 34., 34.),
                    if show { "" } else { "" },
                    "Просмотр изображения",
                    false,
                )
            {
                show = !show;
                ui.data_mut(|d| d.insert_temp(key, show));
            }
            s.text(
                ui.painter(),
                r(b.left() + indent, b.top(), x - b.left() - indent - 6., 44.),
                &format!("{}   ·   {} КБ", file.name, file.size.div_ceil(1024)),
                bold(13.),
                s.ink,
            );
            if image
                && s.button(
                    ui,
                    r(x, b.top() + 5., 104., 34.),
                    "Обложка",
                    "Использовать как обложку",
                    page.photo == Some(i),
                )
            {
                page.photo = if page.photo == Some(i) { None } else { Some(i) };
                changed = true
            }
            if s.button(
                ui,
                r(b.right() - 142., b.top() + 5., 96., 34.),
                "В папке",
                "Показать в проводнике",
                false,
            ) && let Some(file) = file.path(path)
            {
                let _ = std::process::Command::new("explorer.exe")
                    .arg(format!("/select,{}", file.display()))
                    .spawn();
            }
            if s.button(
                ui,
                r(b.right() - 39., b.top() + 5., 34., 34.),
                "\u{e711}",
                "Убрать со страницы",
                false,
            ) {
                remove = Some(i)
            }
            if image && show {
                let width = ui.available_width();
                let preview = ui
                    .allocate_space(vec2(width, (width * 0.32).clamp(128., 308.)))
                    .1;
                if ui.is_rect_visible(preview) {
                    if let Some(img) = self.get(ui.ctx(), file, path) {
                        let size = img.size_vec2();
                        let factor = (preview.width() / size.x).min(preview.height() / size.y);
                        ui.painter().add(
                            epaint::RectShape::filled(
                                Rect::from_center_size(preview.center(), size * factor),
                                10,
                                Color32::WHITE,
                            )
                            .with_texture(img.id(), r(0., 0., 1., 1.)),
                        );
                    } else {
                        s.text(
                            ui.painter(),
                            preview,
                            "Изображение недоступно",
                            bold(14.),
                            s.muted,
                        )
                    }
                }
            }
        }
        if let Some(i) = remove {
            page.assets.remove(i);
            page.photo = page.photo.and_then(|n| {
                if n == i {
                    None
                } else {
                    Some(n - usize::from(n > i))
                }
            });
            changed = true
        }
        if !page.assets.is_empty() {
            ui.add_space(12.)
        }
        changed
    }
}
pub fn banner(p: &Painter, b: Rect, tex: &TextureHandle, top: Color32, dark: bool) {
    let b = b.shrink2(vec2(0., 5.)).translate(vec2(0., 5.));
    let ratio = b.aspect_ratio() / (tex.size_vec2().x / tex.size_vec2().y);
    let uv = Rect::from_center_size(pos2(0.5, 0.5), vec2(ratio.min(1.), (1. / ratio).min(1.)));
    p.add(
        epaint::RectShape::filled(b, 10, Color32::from_gray(if dark { 156 } else { 255 }))
            .with_texture(tex.id(), uv),
    );
    let mut mesh = Mesh::default();
    for (pos, c) in [
        (b.left_top(), top),
        (b.right_top(), top),
        (b.left_top() + vec2(0., 54.), Color32::TRANSPARENT),
        (b.right_top() + vec2(0., 54.), Color32::TRANSPARENT),
    ] {
        mesh.colored_vertex(pos, c)
    }
    mesh.add_triangle(0, 1, 2);
    mesh.add_triangle(2, 1, 3);
    p.add(mesh);
}

pub fn valid_key(name: &str) -> bool {
    name.split_once('.').is_some_and(|(id, ext)| {
        !id.is_empty() && id.bytes().all(|b| b.is_ascii_digit()) && supported(ext)
    })
}
