# Оболочка Windows и рендер обложек

Библиотека Windows x64 рассчитывает BGRA для LandscapeRidge, AuroraSky и PaperDunes. Модуль shell.rs рассчитывает раскладку вкладок, расположение команд боковой панели, состояния подложек и адаптивную панель базы данных. В C7 отрисовку, редактор и хранение обеспечивает клиент .NET. В отдельной сборке Rust R3 библиотека подключена статически к клиенту native/skalda. Для сборки нужен стабильный Rust с поддержкой edition 2024. Используйте тот же процессорный разряд, что у клиента. Запускайте команды из корня проекта.

```powershell
cargo test --release --manifest-path native/skalda_render/Cargo.toml
cargo build --release --manifest-path native/skalda_render/Cargo.toml
dotnet test tests/Skalda.Core.Tests -c Release -p:SkaldaRust=true --filter NativeCoverTests
dotnet test tests/Skalda.ViewModels.Tests -c Release -p:SkaldaRust=true --filter RustShellTests
dotnet publish src/Skalda.UI.WinUI -c Release -p:SkaldaRust=true -o dist/native-x64
```

В поставке DLL должна лежать рядом со Skalda.Core.dll. Обычная сборка без флага не требует Cargo. Для сборки с флагом SkaldaRust обязательно поставляйте совместимую DLL из той же ревизии рядом со Skalda.exe. Резервный код при отсутствии точки входа доступен для генерации обложек. Оболочка выбирает реализацию при компиляции. Для сравнения можно установить AppContext.SetSwitch("Skalda.ManagedCovers", true) до генерации.

Версия landscape_v2 принимает 21 число double в порядке полей структуры Palette. Поле style передаётся отдельно после seed. Значение 0 соответствует горным гребням, 1 — северному сиянию, 2 — дюнам. При изменении порядка меняйте версию точки входа. Массив BGRA закрепляется на время вызовов. Каждый вызов пишет только свою полосу высотой до 32 строк. Количество параллельных операций ограничено тремя. Маленькие буферы до 256 КиБ обрабатывает C#. Задача вызывающего кода — проверять отмену между полосами. Сравнивайте изображения побайтно на всех палитрах, замеряйте отдельно генерацию и время до появления кадра.

При упаковке через scripts/release-milestone.ps1 передавайте -SkaldaRust. Для локальной проверки без публикации добавляйте -NoPublish.
