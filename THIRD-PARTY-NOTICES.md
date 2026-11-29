# Third-Party Notices

Skalda uses the following third-party open-source libraries and platform components.
All runtime dependencies are permissively licensed (`MIT`, `Apache-2.0`, or public domain) alongside the mandated Windows App SDK platform runtime.

## Runtime & Core Dependencies

| Package | Version | License | Copyright / Author |
|---|---|---|---|
| `Microsoft.Data.Sqlite` / `Microsoft.Data.Sqlite.Core` | 10.0.15 | MIT | Microsoft Corporation |
| `SQLitePCLRaw.bundle_e_sqlite3` / `core` / `lib.e_sqlite3` / `provider.e_sqlite3` | 2.1.13 | Apache-2.0 | Eric Sink / Zumero, LLC |
| SQLite (`e_sqlite3`) | bundled | Public Domain | SQLite Authors |
| `CommunityToolkit.Mvvm` | 8.4.2 | MIT | .NET Foundation and Contributors |
| `ClosedXML` | 0.105.0 | MIT | ClosedXML Contributors |
| `ClosedXML.Parser` | 2.0.0 | MIT | ClosedXML Contributors |
| `DocumentFormat.OpenXml` / `DocumentFormat.OpenXml.Framework` | 3.1.1 | MIT | Microsoft Corporation |
| `ExcelNumberFormat` | 1.1.0 | MIT | andersnm |
| `RBush.Signed` | 4.0.0 | MIT | viceroypenguin |
| `SixLabors.Fonts` | 1.0.0 / 1.0.1 | Apache-2.0 | Six Labors |
| `System.DirectoryServices.AccountManagement` (+ `DirectoryServices`, `Protocols`) | 11.0.0 | MIT | Microsoft Corporation |
| `System.Configuration.ConfigurationManager` | 11.0.0 | MIT | Microsoft Corporation |
| `System.Diagnostics.EventLog` | 11.0.0 | MIT | Microsoft Corporation |
| `System.Security.Cryptography.ProtectedData` | 11.0.0 | MIT | Microsoft Corporation |
| `System.IO.Packaging` | 8.0.1 | MIT | Microsoft Corporation |
| `System.Numerics.Tensors` | 9.0.0 | MIT | Microsoft Corporation |

## Windows Platform Runtime

| Component | Version | License | Notes |
|---|---|---|---|
| `Microsoft.WindowsAppSDK` (+ `Base`, `DWrite`, `Foundation`, `InteractiveExperiences`, `Runtime`, `WinUI`, etc.) | 2.7.0 | Microsoft Software License Terms | Mandated WinUI 3 / Windows App SDK runtime (unpackaged, self-contained). `Microsoft.Web.WebView2` is a transitive SDK meta-package dependency and is **not used** by Skalda. |
| `Microsoft.Windows.SDK.BuildTools` | 10.0.28000.2957 | Microsoft Software License Terms | Build-time Windows metadata & toolchain. |

## Test-Only Dependencies (not shipped in application binaries)

| Package | Version | License | Copyright / Author |
|---|---|---|---|
| `xunit` (`xunit.core`, `xunit.assert`, `xunit.abstractions`, `xunit.analyzers`) | 2.9.3 | Apache-2.0 | .NET Foundation and Contributors |
| `xunit.runner.visualstudio` | 3.1.4 | Apache-2.0 | .NET Foundation and Contributors |
| `Microsoft.NET.Test.Sdk` | 17.14.1 | MIT | Microsoft Corporation |
| `FlaUI.UIA3` | 5.0.0 | MIT | Roman Roemer and Contributors |
| `Newtonsoft.Json` | 13.0.3 | MIT | James Newton-King |

## Original & Procedural Assets

- **Application Icon (`Assets/Skalda.ico`)**: Original geometric asset generated via `tools/make-icon.ps1`.
- **UI Chrome Icons (`Helpers/IconData.g.cs`)**: Original 16×16 vector `PathIcon` outlines generated via `tools/make-icons.py`.
- **Paper Texture & Cover Patterns (`PaperTexture`, `CoverPattern`)**: 100% procedurally generated at runtime; no external bitmap textures or stock images are bundled.
