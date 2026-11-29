using System.Globalization;

namespace Skalda.Core.Identity;

public enum AccountNameForm { Plain, DownLevel, UserPrincipalName }

/// <summary>A parsed Windows / Samba AD account name: <c>DOMAIN\user</c>, <c>user@domain.local</c> or a bare <c>user</c>.</summary>
public sealed record DomainAccountName(AccountNameForm Form, string UserName, string? Domain)
{
    private const string BadSamChars = "\"/\\[]:;|=,+*?<>";
    private const string BadUpnChars = "\"/\\[]:;|=,+*?<>@";

    /// <summary>Canonical key that identifies the account: <c>DOMAIN\user</c> (upper-case domain label), or the bare name.</summary>
    public string Canonical => Domain is null ? UserName : $"{DomainLabel}\\{UserName}";

    private string DomainLabel => Form == AccountNameForm.UserPrincipalName ? Domain!.Split('.')[0].ToUpperInvariant() : Domain!.ToUpperInvariant();

    public string? UserPrincipalName => Form == AccountNameForm.UserPrincipalName ? $"{UserName}@{Domain!.ToLowerInvariant()}" : null;

    public static DomainAccountName Parse(string input) =>
        TryParse(input, out var r) ? r! : throw new FormatException($"'{input}' is not a valid account name.");

    public static bool TryParse(string? input, out DomainAccountName? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input.Trim();
        if (s.Any(char.IsControl)) return false;

        var slash = s.IndexOf('\\');
        var at = s.LastIndexOf('@');
        if (slash >= 0 && at >= 0) return false;

        if (slash >= 0)
        {
            if (slash != s.LastIndexOf('\\')) return false;
            var domain = s[..slash];
            var user = s[(slash + 1)..];
            if (!ValidNetBios(domain) || !ValidSam(user)) return false;
            result = new DomainAccountName(AccountNameForm.DownLevel, user, domain);
            return true;
        }
        if (at >= 0)
        {
            var user = s[..at];
            var domain = s[(at + 1)..];
            if (user.Length is 0 or > 64 || user.Any(c => char.IsWhiteSpace(c) || BadUpnChars.Contains(c))) return false;
            if (!ValidDnsName(domain)) return false;
            result = new DomainAccountName(AccountNameForm.UserPrincipalName, user, domain);
            return true;
        }
        if (!ValidSam(s)) return false;
        result = new DomainAccountName(AccountNameForm.Plain, s, null);
        return true;
    }

    private static bool ValidSam(string user) =>
        user.Length is > 0 and <= 20 && user.All(c => !BadSamChars.Contains(c)) && user.Trim() == user && !user.EndsWith('.');

    private static bool ValidNetBios(string d) =>
        d.Length is > 0 and <= 15 && d.All(c => !BadSamChars.Contains(c) && c != '.' && c != ' ');

    private static bool ValidDnsName(string d)
    {
        if (d.Length is 0 or > 253) return false;
        foreach (var label in d.Split('.'))
        {
            if (label.Length is 0 or > 63) return false;
            if (label[0] == '-' || label[^1] == '-') return false;
            if (!label.All(c => char.IsLetterOrDigit(c) || c == '-')) return false;
        }
        return true;
    }
}

/// <summary>A Windows security identifier: <c>S-1-5-21-a-b-c-rid</c>.</summary>
public sealed record SecurityId(long Authority, IReadOnlyList<uint> SubAuthorities)
{
    public const int MaxSubAuthorities = 15;

    public override string ToString() =>
        $"S-1-{Authority.ToString(CultureInfo.InvariantCulture)}{string.Concat(SubAuthorities.Select(s => "-" + s.ToString(CultureInfo.InvariantCulture)))}";

    /// <summary>A domain or machine SID: <c>S-1-5-21-…</c>.</summary>
    public bool IsDomainOrMachine => Authority == 5 && SubAuthorities.Count >= 1 && SubAuthorities[0] == 21;
    /// <summary>An account or group of a domain: <c>S-1-5-21-a-b-c-rid</c>.</summary>
    public bool IsDomainAccount => IsDomainOrMachine && SubAuthorities.Count == 5;
    public uint? Rid => IsDomainAccount ? SubAuthorities[4] : null;

    /// <summary>The part (<c>S-1-5-21-a-b-c</c>) shared by every account of one domain.</summary>
    public string? DomainIdentifier => IsDomainOrMachine && SubAuthorities.Count >= 4
        ? new SecurityId(Authority, SubAuthorities.Take(4).ToList()).ToString() : null;

    public bool IsSameDomain(SecurityId other) => DomainIdentifier is { } d && d == other.DomainIdentifier;

    public static string? WellKnownName(string sid) => sid switch
    {
        "S-1-1-0" => "Everyone",
        "S-1-5-18" => "SYSTEM",
        "S-1-5-32-544" => "BUILTIN\\Administrators",
        "S-1-5-32-545" => "BUILTIN\\Users",
        _ => null,
    };

    public static SecurityId Parse(string s) => TryParse(s, out var r) ? r! : throw new FormatException($"'{s}' is not a valid SID.");

    public static bool TryParse(string? s, out SecurityId? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var parts = s.Trim().Split('-');
        if (parts.Length < 4 || !parts[0].Equals("S", StringComparison.OrdinalIgnoreCase) || parts[1] != "1") return false;
        if (!long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var authority) || authority > 0xFFFFFFFFFFFF) return false;
        var subs = new List<uint>();
        foreach (var p in parts.Skip(3))
        {
            if (p.Length > 1 && p[0] == '0') return false;
            if (!uint.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return false;
            subs.Add(v);
        }
        if (subs.Count > MaxSubAuthorities) return false;
        result = new SecurityId(authority, subs);
        return true;
    }

    /// <summary>Reads the binary SID layout used by Windows and by LDAP's <c>objectSid</c>.</summary>
    public static bool TryFromBinary(ReadOnlySpan<byte> b, out SecurityId? result)
    {
        result = null;
        if (b.Length < 8 || b[0] != 1) return false;
        int count = b[1];
        if (count > MaxSubAuthorities || b.Length != 8 + 4 * count) return false;
        long authority = 0;
        for (var i = 2; i < 8; i++) authority = (authority << 8) | b[i];
        var subs = new List<uint>(count);
        for (var i = 0; i < count; i++) subs.Add(BitConverter.ToUInt32(b.Slice(8 + 4 * i, 4)));
        result = new SecurityId(authority, subs);
        return true;
    }

    public byte[] ToBinary()
    {
        var bytes = new byte[8 + 4 * SubAuthorities.Count];
        bytes[0] = 1;
        bytes[1] = (byte)SubAuthorities.Count;
        for (var i = 0; i < 6; i++) bytes[2 + i] = (byte)(Authority >> (8 * (5 - i)));
        for (var i = 0; i < SubAuthorities.Count; i++) BitConverter.GetBytes(SubAuthorities[i]).CopyTo(bytes, 8 + 4 * i);
        return bytes;
    }
}
