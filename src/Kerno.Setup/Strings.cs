using System.Globalization;

namespace Kerno.Setup;

/// <summary>The few texts of the installer (English and Russian; anything else shows English).</summary>
internal static class Strings
{
    private static readonly Dictionary<string, (string En, string Ru)> Table = new()
    {
        ["title"] = ("Install Kerno", "Установка Kerno"),
        ["intro"] = ("Kerno is a local-first, offline notes and databases workspace. This pre-alpha build is developed with the help of AI; keep backups of your notes.",
                     "Kerno — локальное офлайн-приложение для заметок и баз данных. Эта pre-alpha сборка разработана с помощью ИИ: делайте резервные копии заметок."),
        ["folder"] = ("Install into", "Папка установки"),
        ["browse"] = ("Browse…", "Обзор…"),
        ["desktop"] = ("Desktop shortcut", "Ярлык на рабочем столе"),
        ["startMenu"] = ("Start menu shortcut", "Ярлык в меню «Пуск»"),
        ["launch"] = ("Start Kerno when done", "Запустить Kerno после установки"),
        ["install"] = ("Install", "Установить"),
        ["cancel"] = ("Cancel", "Отмена"),
        ["close"] = ("Close", "Закрыть"),
        ["downloading"] = ("Downloading Kerno… {0}", "Загрузка Kerno… {0}"),
        ["verifying"] = ("Checking the download…", "Проверка загрузки…"),
        ["extracting"] = ("Installing files…", "Установка файлов…"),
        ["finishing"] = ("Creating shortcuts…", "Создание ярлыков…"),
        ["done"] = ("Kerno is installed.", "Kerno установлен."),
        ["failed"] = ("Installation failed", "Не удалось установить"),
        ["noPayload"] = ("This installer has no download address. Use the Kerno.Setup.exe from a release page.", "В установщике нет адреса загрузки. Используйте Kerno.Setup.exe со страницы релиза."),
        ["noFile"] = ("The file was not found: {0}", "Файл не найден: {0}"),
        ["insecure"] = ("Only https downloads are allowed: {0}", "Разрешены только загрузки по https: {0}"),
        ["http"] = ("The server answered with an error: {0}. If the project's GitHub repository is private, the package cannot be downloaded without signing in: download Kerno-v…-win-x64.zip in your browser and run Kerno.Setup.exe --payload <that file>.",
                  "Сервер вернул ошибку: {0}. Если репозиторий проекта на GitHub приватный, пакет нельзя скачать без входа: скачайте Kerno-v…-win-x64.zip в браузере и запустите Kerno.Setup.exe --payload <этот файл>."),
        ["network"] = ("Could not download Kerno. Check the internet connection and try again. ({0})", "Не удалось скачать Kerno. Проверьте подключение к интернету и повторите. ({0})"),
        ["hash"] = ("The download is damaged or was changed (checksum mismatch). Nothing was installed. ({0})", "Загрузка повреждена или изменена (контрольная сумма не совпала). Ничего не установлено. ({0})"),
        ["badPayload"] = ("The download is not a valid Kerno package. ({0})", "Загруженный файл — не пакет Kerno. ({0})"),
        ["badFolder"] = ("Choose a dedicated folder for Kerno, not a system or personal folder: {0}", "Выберите отдельную папку для Kerno, а не системную или личную: {0}"),
        ["running"] = ("Kerno seems to be running or its folder is locked. Close Kerno and try again. ({0})", "Похоже, Kerno запущен или папка занята. Закройте Kerno и повторите. ({0})"),
        ["uninstalled"] = ("Kerno was removed. Your notes were not touched.", "Kerno удалён. Ваши заметки не затронуты."),
        ["uninstallAsk"] = ("Remove Kerno from this PC? Your notes and vaults stay where they are.", "Удалить Kerno с этого ПК? Ваши заметки и хранилища останутся на месте."),
    };

    public static bool Russian { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase)
                                               || CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase);

    public static string T(string key, params object[] args)
    {
        if (!Table.TryGetValue(key, out var t)) return key;
        var s = Russian ? t.Ru : t.En;
        return args.Length == 0 ? s : string.Format(s, args);
    }

    public static string Describe(InstallException ex) => T(ex.Key, ex.Detail);
}
