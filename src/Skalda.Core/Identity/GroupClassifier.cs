namespace Skalda.Core.Identity;

/// <summary>
/// Separates the real directory groups of a domain user (<c>CORP\Domain Users</c>, department groups…) from the technical
/// tokens Windows adds to every logon: <c>NT AUTHORITY\…</c>, <c>BUILTIN\…</c>, Everyone, LOCAL, CONSOLE LOGON, the
/// mandatory integrity label, the "authentication authority asserted identity" claim, local groups of this PC. Names in
/// English and Russian Windows are recognised, and so are well-known SIDs.
/// </summary>
public static class GroupClassifier
{
    private static readonly string[] SystemDomains =
    [
        "NT AUTHORITY", "BUILTIN", "NT SERVICE", "NT VIRTUAL MACHINE", "IIS APPPOOL", "Window Manager", "Font Driver Host",
        "Mandatory Label", "APPLICATION PACKAGE AUTHORITY", "CAPABILITY", "LOCAL SERVICE",
        // Russian Windows
        "NT AUTHORITY", "ЦЕНТР ПАКЕТОВ ПРИЛОЖЕНИЙ", "Метка обязательной проверки", "Обязательная метка", "ВСТРОЕННЫЕ", "ВСТРОЕННЫЙ",
    ];

    private static readonly HashSet<string> SystemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Everyone", "Все", "LOCAL", "ЛОКАЛЬНЫЕ", "Локальные", "CONSOLE LOGON", "КОНСОЛЬНЫЙ ВХОД", "Консольный вход",
        "Authentication authority asserted identity", "Утверждение подлинности, выданное центром проверки подлинности",
        "Удостоверение, подтвержденное центром проверки подлинности", "Service asserted identity", "Удостоверение, подтвержденное службой",
        "Fresh public key identity", "This Organization", "Эта организация", "Authenticated Users", "Прошедшие проверку",
        "INTERACTIVE", "ИНТЕРАКТИВНЫЕ", "Интерактивные", "NETWORK", "СЕТЬ", "BATCH", "SERVICE", "REMOTE INTERACTIVE LOGON",
        "Users", "Пользователи", "Administrators", "Администраторы", "Remote Desktop Users", "Пользователи удаленного рабочего стола",
        "Performance Log Users", "Device Owners", "Владельцы устройства", "Low Mandatory Level", "Medium Mandatory Level",
        "High Mandatory Level", "System Mandatory Level", "Средний обязательный уровень", "Высокий обязательный уровень",
    };

    /// <summary>
    /// True for a logon token rather than a directory group. <paramref name="sid"/>, when known, decides first: only
    /// <c>S-1-5-21-…</c> (domain or machine accounts) can be real groups. <paramref name="machineName"/> marks the local
    /// groups of this PC (<c>PC-NAME\docker-users</c>) as system too.
    /// </summary>
    public static bool IsSystemToken(string name, string? sid = null, string? machineName = null)
    {
        if (sid is not null && !sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase)) return true;
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return true;
        if (trimmed.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) return !trimmed.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase);
        var slash = trimmed.IndexOf('\\');
        if (slash > 0)
        {
            var domain = trimmed[..slash];
            var account = trimmed[(slash + 1)..];
            if (SystemDomains.Any(d => string.Equals(d, domain, StringComparison.OrdinalIgnoreCase))) return true;
            if (machineName is not null && string.Equals(domain, machineName, StringComparison.OrdinalIgnoreCase)) return true;
            return SystemNames.Contains(account) && account is not ("Domain Users" or "Пользователи домена");
        }
        return SystemNames.Contains(trimmed);
    }

    /// <summary>Real groups and system tokens, each sorted, without duplicates.</summary>
    public static (List<string> Groups, List<string> System) Split(IEnumerable<string> names, string? machineName = null)
    {
        var groups = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var system = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in names.Where(n => !string.IsNullOrWhiteSpace(n)))
            (IsSystemToken(n, machineName: machineName) ? system : groups).Add(n.Trim());
        return (groups.ToList(), system.ToList());
    }
}
