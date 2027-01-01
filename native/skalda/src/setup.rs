use crate::{journal::action, skin::*};
use eframe::egui::*;
use std::{
    env, fs, io,
    path::{Path, PathBuf},
};
use winreg::{RegKey, enums::HKEY_CURRENT_USER};
const KEY: &str = r"Software\Microsoft\Windows\CurrentVersion\Uninstall\SkaldaRustR3";
const NAME: &str = "Skalda Rust R3";
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
fn folder(k: &str) -> io::Result<PathBuf> {
    env::var_os(k)
        .map(PathBuf::from)
        .filter(|p| p.is_absolute())
        .ok_or_else(|| io::Error::other(k))
}
fn desktop() -> io::Result<PathBuf> {
    let shell = RegKey::predef(HKEY_CURRENT_USER)
        .open_subkey(r"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders");
    if let Ok(k) = shell
        && let Ok(p) = k.get_value::<String, _>("Desktop")
        && Path::new(&p).is_absolute()
    {
        return Ok(p.into());
    }
    Ok(folder("USERPROFILE")?.join("Desktop"))
}
struct Layout {
    dir: PathBuf,
    menu: PathBuf,
    desktop: PathBuf,
    register: bool,
}
impl Layout {
    fn user() -> Result<Self> {
        Ok(Self {
            dir: folder("LOCALAPPDATA")?.join("Programs/SkaldaRustR3"),
            menu: folder("APPDATA")?.join("Microsoft/Windows/Start Menu/Programs"),
            desktop: desktop()?,
            register: true,
        })
    }
    fn binary(&self) -> PathBuf {
        self.dir.join("Skalda.exe")
    }
    fn install(&self, source: &Path, menu: bool, desktop: bool) -> Result<()> {
        let target = self.binary();
        fs::create_dir_all(&self.dir)?;
        let marker = self.dir.join("SkaldaRustR3.install");
        if target.try_exists()? && fs::read_to_string(&marker).unwrap_or_default() != NAME {
            return Err("В папке уже есть другое приложение".into());
        }
        let tmp = self.dir.join(format!("{}.tmp", crate::relations::uid()));
        fs::copy(source, &tmp)?;
        if let Err(e) = fs::rename(&tmp, &target) {
            let _ = fs::remove_file(tmp);
            return Err(e.into());
        }
        fs::write(marker, NAME)?;
        let shortcut = mslnk::ShellLink::new(&target)?;
        for (dir, enabled) in [(&self.menu, menu), (&self.desktop, desktop)] {
            if enabled {
                fs::create_dir_all(dir)?;
                shortcut.create_lnk(dir.join(format!("{NAME}.lnk")))?;
            }
        }
        if self.register {
            let (key, _) = RegKey::predef(HKEY_CURRENT_USER).create_subkey(KEY)?;
            key.set_value("DisplayName", &NAME)?;
            key.set_value("DisplayVersion", &env!("CARGO_PKG_VERSION"))?;
            key.set_value("DisplayIcon", &target.to_string_lossy().as_ref())?;
            key.set_value(
                "UninstallString",
                &format!("\"{}\" --uninstall", target.display()),
            )?;
        }
        Ok(())
    }
    fn uninstall(&self) -> Result<()> {
        let marker = self.dir.join("SkaldaRustR3.install");
        if fs::read_to_string(&marker)? != NAME {
            return Err("Не найдена установка Skalda Rust R3".into());
        }
        let target = self.binary();
        if target.exists() {
            let tmp = self
                .dir
                .join(format!("removed-{}.tmp", crate::relations::uid()));
            fs::rename(target, &tmp)?;
            let _ = fs::remove_file(tmp);
        }
        for dir in [&self.desktop, &self.menu] {
            let link = dir.join(format!("{NAME}.lnk"));
            if link.try_exists()? {
                fs::remove_file(link)?
            }
        }
        if self.register {
            let root = RegKey::predef(HKEY_CURRENT_USER);
            if root.open_subkey(KEY).is_ok() {
                root.delete_subkey(KEY)?
            }
        }
        fs::remove_file(marker)?;
        let _ = fs::remove_dir(&self.dir);
        Ok(())
    }
}
pub struct Setup {
    pub remove: bool,
    menu: bool,
    desktop: bool,
    pub dark: bool,
    status: String,
    done: bool,
}
impl Setup {
    pub fn new(remove: bool) -> Self {
        Self {
            remove,
            menu: true,
            desktop: false,
            dark: false,
            status: String::new(),
            done: false,
        }
    }
    pub fn show(&mut self, ctx: &Context, demo: bool) {
        let s = Skin::new(self.dark, 0);
        let mut v = if self.dark {
            Visuals::dark()
        } else {
            Visuals::light()
        };
        v.override_text_color = Some(s.ink);
        ctx.set_visuals(v);
        CentralPanel::default().frame(Frame::NONE.fill(s.base)).show(ctx,|ui|{
 let b=Rect::from_center_size(ui.max_rect().center(),vec2(512.,392.));s.shade(ui.painter(),b,16,16);ui.painter().rect_filled(b,16,s.paper);
 let bar=r(b.left(),b.top(),512.,88.);
 ui.painter().rect_filled(bar,CornerRadius{nw:16,ne:16,sw:0,se:0},if s.dark{col(0x243b35)}else{col(0x315649)});
 s.text(ui.painter(),bar.shrink2(vec2(26.,0.)),NAME,bold(27.),Color32::WHITE);
 let toggle=r(bar.right()-62.,bar.top()+26.,36.,36.);s.raised(ui.painter(),toggle,s.plate);
 if s.button(ui,toggle,if self.dark{""}else{""},"Сменить тему",false){self.dark^=true}
 ui.scope_builder(UiBuilder::new().max_rect(r(b.left()+26.,b.top()+110.,460.,216.)),|ui|{
 ui.spacing_mut().item_spacing.y=9.;
 ui.label(RichText::new(if self.remove{"Удаление приложения"}else{"Установка для текущего пользователя"}).font(bold(19.)));
 if self.done{ui.label(if self.remove{"Приложение удалено. Ваши заметки сохранены."}else{"Установка завершена. Можно открыть Skalda."});}
 else if self.remove{ui.label("Будут удалены приложение R3 и его ярлыки. Заметки, вложения, резервные копии и предыдущие версии останутся на компьютере.");}
 else{ui.label("Установка без подключения к интернету. Заметки и резервные копии хранятся отдельно от приложения.");
 ui.label(RichText::new(r"%LOCALAPPDATA%\Programs\SkaldaRustR3").color(s.muted));s.check(ui,&mut self.menu,crate::locale::tr("Добавить в меню «Пуск»"),false);s.check(ui,&mut self.desktop,crate::locale::tr("Создать ярлык на рабочем столе"),false);}
 if !self.status.is_empty(){ui.label(RichText::new(&self.status).color(s.accent));}
 });
 ui.scope_builder(UiBuilder::new().max_rect(r(b.left()+26.,b.bottom()-62.,460.,40.)),|ui|{
 ui.columns(2,|cols|{
 if action(&mut cols[0],s,if self.done{"Закрыть"}else{"Отмена"},false){ctx.send_viewport_cmd(ViewportCommand::Close)}
 if !(self.done&&self.remove)&&action(&mut cols[1],s,if self.done{"Открыть Skalda"}else if self.remove{"Удалить"}else{"Установить"},true)&&!demo{
 let operation=||->Result<()>{let layout=Layout::user()?;if self.done{std::process::Command::new(layout.binary()).spawn()?;ctx.send_viewport_cmd(ViewportCommand::Close);Ok(())}else if self.remove{layout.uninstall()}else{layout.install(&env::current_exe()?,self.menu,self.desktop)}};
 match operation(){Ok(())=>{self.done=true;self.status.clear()},Err(e)=>self.status=e.to_string()}
 }
 });
 });
 });
    }
}
impl eframe::App for Setup {
    fn update(&mut self, ctx: &Context, _: &mut eframe::Frame) {
        self.show(ctx, false)
    }
}
pub fn start() -> Result<bool> {
    let uninstall = env::args_os().skip(1).any(|s| s == "--uninstall");
    let install = env::args_os().skip(1).any(|s| s == "--install")
        || env::current_exe()?.file_name().is_some_and(|s| {
            s.to_string_lossy()
                .to_lowercase()
                .starts_with("skalda.setup")
        });
    if !uninstall && !install {
        return Ok(false);
    }
    let options = eframe::NativeOptions {
        viewport: ViewportBuilder::default()
            .with_inner_size([574., 456.])
            .with_resizable(false),
        ..Default::default()
    };
    eframe::run_native(
        NAME,
        options,
        Box::new(move |cc| {
            fonts(&cc.egui_ctx);
            Ok(Box::new(Setup::new(uninstall)))
        }),
    )?;
    Ok(true)
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn isolated_setup() {
        let dir = env::temp_dir().join(crate::relations::uid());
        let plan = Layout {
            dir: dir.join("app"),
            menu: dir.join("menu"),
            desktop: dir.join("desktop"),
            register: false,
        };
        fs::create_dir_all(&dir).unwrap();
        fs::write(dir.join("notes"), "untouched").unwrap();
        let exe = env::current_exe().unwrap();
        plan.install(&exe, true, true).unwrap();
        assert_eq!(fs::read(&exe).unwrap(), fs::read(plan.binary()).unwrap());
        let link = plan.menu.join(format!("{NAME}.lnk"));
        assert_eq!(fs::read(&link).unwrap()[..4], [76, 0, 0, 0]);
        plan.uninstall().unwrap();
        assert!(!link.exists());
        assert!(!plan.binary().exists());
        assert_eq!(fs::read_to_string(dir.join("notes")).unwrap(), "untouched");
        fs::remove_dir_all(dir).unwrap()
    }
}
