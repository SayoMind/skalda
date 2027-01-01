use crate::model::Book;
use std::{
    fs,
    io::{self, Write},
    path::Path,
};
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
pub fn write(book: &Book, workspace: &Path) -> Result<String> {
    let dir = workspace.parent().ok_or("Нет папки")?;
    let backup = dir.join("Backups");
    fs::create_dir_all(&backup)?;
    let path = backup.join(format!(
        "Skalda-{}.zip",
        chrono::Local::now().format("%Y%m%d-%H%M%S-%3f")
    ));
    let tmp = path.with_extension("part");
    let mut z = zip::ZipWriter::new(fs::File::create_new(&tmp)?);
    let options = zip::write::SimpleFileOptions::default()
        .compression_method(zip::CompressionMethod::Deflated);
    z.start_file("workspace.json", options)?;
    serde_json::to_writer(&mut z, book)?;
    let files = dir.join("Files");
    if files.try_exists()? {
        for item in fs::read_dir(files)? {
            let file = item?;
            if !file.file_type()?.is_file()
                || !crate::media::valid_key(&file.file_name().to_string_lossy())
            {
                continue;
            }
            z.start_file(
                format!("Files/{}", file.file_name().to_string_lossy()),
                options,
            )?;
            io::copy(&mut fs::File::open(file.path())?, &mut z)?;
        }
    }
    let mut out = z.finish()?;
    out.flush()?;
    out.sync_all()?;
    drop(out);
    fs::rename(tmp, &path)?;
    Ok(path.display().to_string())
}
pub fn read(path: &Path, workspace: &Path) -> Result<Option<std::path::PathBuf>> {
    let mut z = zip::ZipArchive::new(fs::File::open(path)?)?;
    if z.index_for_name("workspace.json").is_none() {
        return Ok(None);
    }
    let base = workspace.parent().ok_or("Нет папки")?;
    let dir = base.join(format!(
        "Restore-{}",
        chrono::Local::now().format("%Y%m%d-%H%M%S-%3f")
    ));
    fs::create_dir(&dir)?;
    let file = dir.join("workspace.json");
    use std::io::Read;
    let copy = |entry: zip::read::ZipFile<'_, fs::File>, dest: &Path, limit: u64| -> Result<()> {
        if entry.size() > limit {
            return Err("Слишком большой файл в архиве".into());
        }
        if io::copy(&mut entry.take(limit + 1), &mut fs::File::create_new(dest)?)? > limit {
            return Err("Превышен лимит распаковки".into());
        }
        Ok(())
    };
    copy(z.by_name("workspace.json")?, &file, 512 * 1024 * 1024)?;
    Book::read(&file)?;
    fs::create_dir(dir.join("Files"))?;
    let mut left = 4u64 * 1024 * 1024 * 1024;
    for i in 0..z.len() {
        let entry = z.by_index(i)?;
        let Some(name) = entry.name().strip_prefix("Files/") else {
            continue;
        };
        if !crate::media::valid_key(name) {
            return Err("Недопустимое имя файла в архиве".into());
        }
        let dest = dir.join("Files").join(name);
        left = left.checked_sub(entry.size()).ok_or("Архив больше 4 ГиБ")?;
        copy(entry, &dest, 128 * 1024 * 1024)?;
    }
    Ok(Some(dir))
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn archive() {
        let dir = std::env::temp_dir().join(format!("skalda-archive-{}", std::process::id()));
        fs::create_dir_all(dir.join("Files")).unwrap();
        let file = dir.join("workspace.json");
        fs::write(dir.join("Files/123.pdf"), b"test").unwrap();
        let mut b = Book::default();
        b.pages[0].title = "Архив".into();
        let zip = write(&b, &file).unwrap();
        let restored = read(Path::new(&zip), &file).unwrap().unwrap();
        assert_eq!(
            Book::read(&restored.join("workspace.json")).unwrap().pages[0].title,
            "Архив"
        );
        assert_eq!(fs::read(restored.join("Files/123.pdf")).unwrap(), b"test");
        assert!(!file.exists());
        assert!(!crate::media::valid_key("../x.pdf"));
        fs::remove_dir_all(dir).unwrap();
    }
}
