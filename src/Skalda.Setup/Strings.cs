using System.Globalization;

namespace Skalda.Setup;

/// <summary>The few texts of the installer (English and Russian; anything else shows English).</summary>
internal static class Strings
{
    private static readonly Dictionary<string, (string En, string Ru)> Table = new()
    {
        ["title"] = ("Install Skalda", "Установка Skalda"),
        ["intro"] = ("Skalda is a local-first, offline notes and databases workspace. This public beta build is developed with AI assistance; keep backups of your notes.",
                     "Skalda — локальное офлайн-приложение для заметок и баз данных. Эта публичная бета-сборка разработана с помощью ИИ: делайте резервные копии заметок."),
        ["folder"] = ("Install into", "Папка установки"),
        ["browse"] = ("Browse…", "Обзор…"),
        ["desktop"] = ("Desktop shortcut", "Ярлык на рабочем столе"),
        ["startMenu"] = ("Start menu shortcut", "Ярлык в меню «Пуск»"),
        ["launch"] = ("Start Skalda when done", "Запустить Skalda после установки"),
        ["firewall"] = ("Allow LAN collaboration (add Windows Firewall exception)", "Разрешить совместную работу в локальной сети (добавить исключение в Брандмауэр Windows)"),
        ["firewallUac"] = ("Allow LAN collaboration (Windows Firewall exception — will request administrator approval)", "Разрешить совместную работу в локальной сети (исключение в Брандмауэр Windows — запросит права администратора)"),
        ["doneFirewallSkipped"] = ("Skalda is installed. Windows Firewall rule was skipped (no administrator permission) — you can add it later in Settings.", "Skalda установлен. Правило Брандмауэра Windows пропущено (нет прав администратора) — его можно добавить позже в Настройках."),
        ["install"] = ("Install", "Установить"),
        ["cancel"] = ("Cancel", "Отмена"),
        ["close"] = ("Close", "Закрыть"),
        ["downloading"] = ("Downloading Skalda… {0}", "Загрузка Skalda… {0}"),
        ["verifying"] = ("Checking the download…", "Проверка загрузки…"),
        ["extracting"] = ("Installing files…", "Установка файлов…"),
        ["finishing"] = ("Creating shortcuts…", "Создание ярлыков…"),
        ["done"] = ("Skalda is installed.", "Skalda установлен."),
        ["failed"] = ("Installation failed", "Не удалось установить"),
        ["noPayload"] = ("This installer has no download address. Use the Skalda.Setup.exe from a release page.", "В установщике нет адреса загрузки. Используйте Skalda.Setup.exe со страницы релиза."),
        ["noFile"] = ("The file was not found: {0}", "Файл не найден: {0}"),
        ["insecure"] = ("Only https downloads are allowed: {0}", "Разрешены только загрузки по https: {0}"),
        ["http"] = ("The server answered with an error: {0}. If the project's GitHub repository is private, the package cannot be downloaded without signing in: download Skalda-v…-win-x64.zip in your browser and run Skalda.Setup.exe --payload <that file>.",
                  "Сервер вернул ошибку: {0}. Если репозиторий проекта на GitHub приватный, пакет нельзя скачать без входа: скачайте Skalda-v…-win-x64.zip в браузере и запустите Skalda.Setup.exe --payload <этот файл>."),
        ["network"] = ("Could not download Skalda. Check the internet connection and try again. ({0})", "Не удалось скачать Skalda. Проверьте подключение к интернету и повторите. ({0})"),
        ["hash"] = ("The download is damaged or was changed (checksum mismatch). Nothing was installed. ({0})", "Загрузка повреждена или изменена (контрольная сумма не совпала). Ничего не установлено. ({0})"),
        ["badPayload"] = ("The download is not a valid Skalda package. ({0})", "Загруженный файл — не пакет Skalda. ({0})"),
        ["badFolder"] = ("Choose a dedicated folder for Skalda, not a system or personal folder: {0}", "Выберите отдельную папку для Skalda, а не системную или личную: {0}"),
        ["removeFirewall"] = ("Could not remove firewall rules for {0}. Retry with administrator approval.", "Не удалось удалить правила брандмауэра для {0}. Повторите с правами администратора."),
        ["running"] = ("Skalda seems to be running or its folder is locked. Close Skalda and try again. ({0})", "Похоже, Skalda запущен или папка занята. Закройте Skalda и повторите. ({0})"),
        ["uninstalled"] = ("Skalda was removed. Your notes were not touched.", "Skalda удалён. Ваши заметки не затронуты."),
        ["uninstallAsk"] = ("Remove Skalda from this PC? Your notes and vaults stay where they are.", "Удалить Skalda с этого ПК? Ваши заметки и хранилища останутся на месте."),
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
