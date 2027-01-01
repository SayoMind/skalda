use crate::{journal::action, skin::*};
use eframe::egui::*;
use std::{
    fs,
    io::{Read, Result},
    os::windows::process::CommandExt,
    path::PathBuf,
    process::{Command, Stdio},
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
        mpsc,
    },
    thread,
    time::{Duration, Instant},
};

#[derive(Clone, Copy, PartialEq, Debug)]
enum Kind {
    Js,
    Python,
    Ps,
    Cmd,
    Shell,
    Cs,
    Html,
    Svg,
}
impl Kind {
    fn parse(s: &str) -> Option<Self> {
        Some(match s.trim().to_ascii_lowercase().as_str() {
            "js" | "javascript" | "node" | "nodejs" => Self::Js,
            "python" | "py" | "python3" => Self::Python,
            "ps" | "powershell" | "pwsh" | "ps1" => Self::Ps,
            "cmd" | "batch" | "bat" => Self::Cmd,
            "shell" | "bash" | "sh" | "zsh" => Self::Shell,
            "cs" | "c#" | "csharp" => Self::Cs,
            "htm" | "html" => Self::Html,
            "svg" => Self::Svg,
            _ => return None,
        })
    }
    fn spec(
        self,
    ) -> (
        &'static str,
        &'static [&'static str],
        &'static [&'static str],
    ) {
        match self {
            Self::Js => ("js", &["node.exe"], &[]),
            Self::Python => ("py", &["py.exe", "python.exe", "python3.exe"], &["-u"]),
            Self::Ps => (
                "ps1",
                &["pwsh.exe", "powershell.exe"],
                &["-NoProfile", "-File"],
            ),
            Self::Cmd => ("cmd", &["cmd.exe"], &["/d", "/c"]),
            Self::Shell => ("sh", &["bash.exe"], &[]),
            Self::Cs => ("cs", &["dotnet.exe"], &["run", "--file"]),
            Self::Html => ("html", &["explorer.exe"], &[]),
            Self::Svg => ("svg", &["explorer.exe"], &[]),
        }
    }
}
fn locate(names: &[&str]) -> Result<PathBuf> {
    let paths = std::env::var_os("PATH").unwrap_or_default();
    for name in names {
        for d in std::env::split_paths(&paths).filter(|p| p.is_absolute()) {
            let p = d.join(name);
            if p.is_file() && p.metadata().is_ok_and(|m| m.len() > 0) {
                return Ok(p);
            }
        }
    }
    Err(std::io::Error::other(format!(
        "Не найден интерпретатор {}",
        names.join(" / ")
    )))
}
fn collect(mut pipe: impl Read + Send + 'static, send: mpsc::SyncSender<String>) {
    thread::spawn(move || {
        let mut data = vec![0; 4096];
        let mut budget = 65536;
        while let Ok(n) = pipe.read(&mut data) {
            if n == 0 {
                break;
            }
            if budget == 0 {
                continue;
            }
            let count = n.min(budget);
            budget -= count;
            if send
                .send(String::from_utf8_lossy(&data[..count]).into_owned())
                .is_err()
            {
                break;
            }
            if budget == 0 {
                let _ = send.send("\nВывод ограничен 64 КиБ.\n".into());
            }
        }
    });
}
fn run(
    kind: Kind,
    code: &str,
    stop: Arc<AtomicBool>,
    send: mpsc::SyncSender<String>,
    terminal: bool,
) -> Result<String> {
    let (ext, tools, args) = kind.spec();
    let tool = locate(tools)?;
    let dir = std::env::temp_dir().join(format!(
        "Skalda-{}-{}",
        std::process::id(),
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .unwrap_or_default()
            .as_nanos()
    ));
    fs::create_dir(&dir)?;
    let name = format!("snippet.{ext}");
    let file = dir.join(&name);
    fs::write(&file, code)?;
    let preview = matches!(kind, Kind::Html | Kind::Svg);
    let mut cmd = Command::new(tool);
    cmd.current_dir(&dir).args(args).env("PYTHONUTF8", "1");
    if preview {
        cmd.arg(&file).spawn()?;
        return Ok(format!("Открыт файл {}", file.display()));
    }
    cmd.arg(name);
    if terminal {
        cmd.creation_flags(0x10).spawn()?.wait()?;
        let _ = fs::remove_file(file);
        let _ = fs::remove_dir(dir);
        return Ok("Терминал закрыт".into());
    }
    let start = Instant::now();
    let mut child = cmd
        .creation_flags(0x08000000)
        .stdin(Stdio::null())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()?;
    collect(child.stdout.take().unwrap(), send.clone());
    collect(child.stderr.take().unwrap(), send);
    let result = loop {
        if let Some(status) = child.try_wait()? {
            break format!(
                "Код выхода {}   ·   {} мс",
                status.code().unwrap_or(-1),
                start.elapsed().as_millis()
            );
        }
        if stop.load(Ordering::Acquire) || start.elapsed() > Duration::from_secs(30) {
            if let Some(root) = std::env::var_os("SystemRoot") {
                let _ = Command::new(PathBuf::from(root).join("System32/taskkill.exe"))
                    .args(["/T", "/F", "/PID", &child.id().to_string()])
                    .creation_flags(0x08000000)
                    .output();
            }
            let _ = child.kill();
            let _ = child.wait();
            break if stop.load(Ordering::Acquire) {
                "Выполнение остановлено"
            } else {
                "Превышено время выполнения (30 с)"
            }
            .into();
        }
        thread::sleep(Duration::from_millis(20));
    };
    let _ = fs::remove_file(file);
    let _ = fs::remove_dir(dir);
    Ok(result)
}
#[derive(Default)]
pub struct Runner {
    pending: Option<(String, String)>,
    rx: Option<mpsc::Receiver<String>>,
    stop: Arc<AtomicBool>,
    output: String,
    visible: bool,
    terminal: bool,
}
impl Drop for Runner {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Release)
    }
}
impl Runner {
    pub fn supports(lang: &str) -> bool {
        Kind::parse(lang).is_some()
    }
    pub fn ask(&mut self, lang: String, code: String) {
        if self.rx.is_none() {
            self.pending = Some((lang, code));
        }
        self.visible = true
    }
    pub fn demo(&mut self) {
        self.visible = true;
        self.output = "Сумма за неделю   42\n\nКод выхода 0   ·   36 мс".into();
    }
    fn start(&mut self, kind: Kind, code: String, terminal: bool) {
        let (tx, rx) = mpsc::sync_channel(64);
        self.rx = Some(rx);
        self.output.clear();
        self.pending = None;
        self.terminal = terminal;
        self.stop = Arc::default();
        let stop = self.stop.clone();
        thread::spawn(move || {
            let (sender, stream) = mpsc::sync_channel(64);
            let worker = thread::spawn(move || run(kind, &code, stop, sender, terminal));
            for item in stream {
                let _ = tx.send(item);
            }
            let outcome = worker
                .join()
                .ok()
                .map(|r| r.unwrap_or_else(|e| e.to_string()))
                .unwrap_or_else(|| "Ошибка выполнения".into());
            let _ = tx.send(format!("\n{outcome}"));
        });
    }
    pub fn show(&mut self, ctx: &Context, s: Skin) {
        if let Some(rx) = &self.rx {
            loop {
                match rx.try_recv() {
                    Ok(t) => self.output.push_str(&t),
                    Err(mpsc::TryRecvError::Disconnected) => {
                        self.rx = None;
                        break;
                    }
                    Err(_) => {
                        ctx.request_repaint_after(Duration::from_millis(40));
                        break;
                    }
                }
            }
        }
        if !self.visible {
            return;
        }
        let mut open = true;
        let mut launch = None;
        Window::new(if self.pending.is_some(){"Запуск кода"}else{"Результат"}).id(Id::new("run")).open(&mut open).fade_in(crate::skin::duration(0.18)>0.).collapsible(false).resizable(false).anchor(Align2::RIGHT_TOP,[-20.,122.]).frame(Frame::window(&ctx.style()).fill(s.overlay()).inner_margin(16).corner_radius(12).stroke(Stroke::NONE)).show(ctx,|ui|{
 ui.set_width(380.);
 if let Some((lang,code))=&self.pending{
 ui.label(RichText::new(lang).font(bold(15.)));
 let kind=Kind::parse(lang).unwrap();let preview=matches!(kind,Kind::Html|Kind::Svg);
 ui.label(crate::locale::tr("Код получит права вашей учётной записи. Запускайте только знакомый и проверенный код."));
 ui.add_space(8.);
 ScrollArea::both().max_height(136.).show(ui,|ui|{ui.monospace(code);});
 ui.add_space(12.);
 if action(ui,s,if preview{"Открыть файл"}else{"Запустить"},true){launch=Some((kind,code.clone(),false))}
 if !preview && action(ui,s,"В отдельном терминале",false){launch=Some((kind,code.clone(),true))}
 }else{
 ScrollArea::vertical().max_height(242.).stick_to_bottom(true).show(ui,|ui|{ui.add(Label::new(RichText::new(&self.output).monospace()).wrap());});
 ui.add_space(10.);
 if self.rx.is_some(){ui.label(crate::locale::tr("Выполняется…"));if !self.terminal&&action(ui,s,"Остановить",false){self.stop.store(true,Ordering::Release)}}
 if action(ui,s,"Копировать результат",false){ctx.copy_text(self.output.clone())}
 }
 });
        if let Some((k, c, t)) = launch {
            self.start(k, c, t)
        }
        if !open || ctx.input(|i| i.key_pressed(Key::Escape)) {
            self.visible = false;
            self.pending = None;
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn execution() {
        assert_eq!(Kind::parse("sql"), None);
        assert_eq!(Kind::parse("CS"), Some(Kind::Cs));
        if locate(&["node.exe"]).is_err() {
            return;
        }
        let (tx, rx) = mpsc::sync_channel(64);
        let result = run(
            Kind::Js,
            "console.log('Проверка',6*7)",
            Arc::default(),
            tx,
            false,
        )
        .unwrap();
        assert!(result.contains("выхода 0"));
        assert!(rx.iter().collect::<String>().contains("Проверка 42"));
        let (tx, _) = mpsc::sync_channel(64);
        assert!(
            run(
                Kind::Js,
                "setTimeout(()=>{},5000)",
                Arc::new(AtomicBool::new(true)),
                tx,
                false
            )
            .unwrap()
            .contains("остановлено")
        );
    }
}
