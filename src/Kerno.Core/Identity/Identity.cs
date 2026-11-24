using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kerno.Core.Identity;

public enum ProfileKind { Local, Domain }

/// <summary>Who made an edit or comment. Carried by the workspace and stamped on every revision and comment.</summary>
public sealed record AuthorInfo(string Id, string Name, string? DomainAccount = null, string? PublicKey = null, Func<byte[], byte[]>? Sign = null)
{
    public static readonly AuthorInfo Anonymous = new("local-anonymous", "Local user");
}

/// <summary>A person who can use Kerno on this PC: a local profile or a (Samba) Active Directory user.</summary>
public sealed class UserProfile
{
    public string Id { get; set; } = "";
    public ProfileKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string Avatar { get; set; } = "🙂";
    /// <summary>Canonical <c>DOMAIN\user</c> for domain profiles.</summary>
    public string? DomainAccount { get; set; }
    public string? UserPrincipalName { get; set; }
    public string? Sid { get; set; }
    public List<string> Groups { get; set; } = [];
    /// <summary>Ed25519 public key, base64.</summary>
    public string PublicKey { get; set; } = "";
    /// <summary>The private seed protected by the platform (DPAPI on Windows), base64.</summary>
    public string ProtectedSeed { get; set; } = "";
    public string? PinSalt { get; set; }
    public string? PinHash { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }

    [JsonIgnore] public bool HasPin => PinHash is not null;
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Nickname) ? Name : Nickname;
}

public sealed record DomainInfo(bool IsJoined, string? DomainName);

/// <summary>What the domain tells us about a user.</summary>
public sealed record DomainUser(string DomainAccount, string? UserPrincipalName, string DisplayName, string Sid, IReadOnlyList<string> Groups);

/// <summary>Windows (or other) access to the directory. Implemented in the platform layer.</summary>
public interface IDomainProvider
{
    DomainInfo GetDomainInfo();
    /// <summary>The Windows account running Kerno, when the PC is in a domain and the user signed in with a domain account.</summary>
    DomainUser? GetCurrentUser();
    /// <summary>
    /// Checks a login (<c>user@domain.local</c> or <c>DOMAIN\user</c>) and password against the directory. <paramref name="server"/>
    /// names a domain controller or domain to ask (null: the domain of the login). Returns null when the password is rejected;
    /// throws <see cref="IdentityException"/> when the directory cannot be asked.
    /// </summary>
    DomainUser? Authenticate(string login, string password, string? server = null);
}

/// <summary>Protects the private key at rest (DPAPI on Windows).</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

/// <summary>Stores secrets without protection. For tests and platforms with no protector; never the Windows default.</summary>
public sealed class PlainSecretProtector : ISecretProtector
{
    public byte[] Protect(byte[] data) => data.ToArray();
    public byte[] Unprotect(byte[] data) => data.ToArray();
}

/// <summary>Why a sign-in or profile action failed. <see cref="Code"/> is stable (the UI translates it); the message is for the log.</summary>
public sealed class IdentityException(string code, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;

    public const string NameRequired = "NameRequired", NotJoined = "NotJoined", NotDomainAccount = "NotDomainAccount",
        NotAvailable = "NotAvailable", LoginFormat = "LoginFormat", PasswordRequired = "PasswordRequired", Rejected = "Rejected",
        ProfileNotFound = "ProfileNotFound", WrongPin = "WrongPin", NobodySignedIn = "NobodySignedIn", Unreachable = "Unreachable",
        Timeout = "Timeout", DomainError = "DomainError", PinTooShort = "PinTooShort";
}

public interface IIdentityService
{
    IReadOnlyList<UserProfile> Profiles { get; }
    UserProfile? Current { get; }
    event EventHandler? Changed;

    UserProfile CreateLocalProfile(string name, string? nickname, string? avatar, string? pin);
    DomainInfo GetDomainInfo();
    UserProfile SignInWithCurrentDomainUser();
    UserProfile SignInWithDomainCredentials(string login, string password, string? server = null);
    void SwitchTo(string profileId, string? pin = null);
    void SignOut();
    void DeleteProfile(string profileId);
    AuthorInfo CurrentAuthor { get; }
    byte[] Sign(byte[] data);
}

/// <summary>
/// Profiles in <c>profiles.json</c> next to the app settings. Each profile owns an Ed25519 key pair; the seed is
/// protected by <see cref="ISecretProtector"/>. Domain passwords are checked and never stored.
/// </summary>
public sealed class IdentityService : IIdentityService
{
    private sealed class Store
    {
        public string? CurrentId { get; set; }
        public List<UserProfile> Profiles { get; set; } = [];
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private readonly ISecretProtector _protector;
    private readonly IDomainProvider? _domain;
    private readonly Func<DateTimeOffset> _now;
    private Store _store;

    public IdentityService(string path, ISecretProtector protector, IDomainProvider? domain = null, Func<DateTimeOffset>? now = null)
    {
        _path = path;
        _protector = protector;
        _domain = domain;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _store = Load();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<UserProfile> Profiles => _store.Profiles;
    public UserProfile? Current => _store.Profiles.FirstOrDefault(p => p.Id == _store.CurrentId);

    public AuthorInfo CurrentAuthor
    {
        get
        {
            var p = Current;
            if (p is null) return AuthorInfo.Anonymous;
            return new AuthorInfo(AuthorId(p), p.DisplayName, p.DomainAccount, p.PublicKey, Sign);
        }
    }

    /// <summary>Domain accounts are identified by SID (falling back to the name), local ones by profile id.</summary>
    public static string AuthorId(UserProfile p) => p.Kind == ProfileKind.Domain ? p.Sid ?? p.DomainAccount ?? p.Id : p.Id;

    public UserProfile CreateLocalProfile(string name, string? nickname, string? avatar, string? pin)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new IdentityException(IdentityException.NameRequired, "A name is required.");
        var p = NewProfile(ProfileKind.Local, name.Trim(), nickname?.Trim() ?? "", avatar);
        if (!string.IsNullOrEmpty(pin))
        {
            if (pin.Length < 4) throw new IdentityException(IdentityException.PinTooShort, "A PIN has at least 4 characters.");
            SetPin(p, pin);
        }
        _store.Profiles.Add(p);
        _store.CurrentId = p.Id;
        Save();
        return p;
    }

    public DomainInfo GetDomainInfo() => _domain?.GetDomainInfo() ?? new DomainInfo(false, null);

    public UserProfile SignInWithCurrentDomainUser()
    {
        var info = GetDomainInfo();
        if (!info.IsJoined) throw new IdentityException(IdentityException.NotJoined, "This PC is not joined to a domain.");
        var user = _domain!.GetCurrentUser() ?? throw new IdentityException(IdentityException.NotDomainAccount, "The current Windows account is not a domain account.");
        return AdoptDomainUser(user);
    }

    public UserProfile SignInWithDomainCredentials(string login, string password, string? server = null)
    {
        if (_domain is null) throw new IdentityException(IdentityException.NotAvailable, "Domain sign-in is not available on this platform.");
        if (!DomainAccountName.TryParse(login, out var name) || name!.Form == AccountNameForm.Plain)
            throw new IdentityException(IdentityException.LoginFormat, "Enter the login as user@domain.local or DOMAIN\\user.");
        if (string.IsNullOrEmpty(password)) throw new IdentityException(IdentityException.PasswordRequired, "A password is required.");
        var user = _domain.Authenticate(login.Trim(), password, string.IsNullOrWhiteSpace(server) ? null : server.Trim()) ?? throw new IdentityException(IdentityException.Rejected, "The domain rejected the user name or password.");
        return AdoptDomainUser(user);
    }

    private UserProfile AdoptDomainUser(DomainUser user)
    {
        var existing = _store.Profiles.FirstOrDefault(p => p.Kind == ProfileKind.Domain &&
            (p.Sid is not null ? p.Sid == user.Sid : string.Equals(p.DomainAccount, user.DomainAccount, StringComparison.OrdinalIgnoreCase)));
        var p = existing ?? NewProfile(ProfileKind.Domain, user.DisplayName, "", null);
        p.Name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.DomainAccount : user.DisplayName;
        p.DomainAccount = user.DomainAccount;
        p.UserPrincipalName = user.UserPrincipalName;
        p.Sid = user.Sid;
        p.Groups = user.Groups.ToList();
        if (existing is null) _store.Profiles.Add(p);
        _store.CurrentId = p.Id;
        Save();
        return p;
    }

    public void SwitchTo(string profileId, string? pin = null)
    {
        var p = _store.Profiles.FirstOrDefault(x => x.Id == profileId) ?? throw new IdentityException(IdentityException.ProfileNotFound, "Profile not found.");
        if (p.HasPin && !VerifyPin(p, pin)) throw new IdentityException(IdentityException.WrongPin, "Wrong PIN.");
        _store.CurrentId = p.Id;
        Save();
    }

    public void SignOut()
    {
        _store.CurrentId = null;
        Save();
    }

    public void DeleteProfile(string profileId)
    {
        if (_store.Profiles.RemoveAll(p => p.Id == profileId) == 0) return;
        if (_store.CurrentId == profileId) _store.CurrentId = null;
        Save();
    }

    public byte[] Sign(byte[] data)
    {
        var p = Current ?? throw new IdentityException(IdentityException.NobodySignedIn, "Nobody is signed in.");
        return Ed25519.Sign(UnprotectSeed(p), data);
    }

    public byte[] UnprotectSeed(UserProfile p) => _protector.Unprotect(Convert.FromBase64String(p.ProtectedSeed));

    // ---------------------------------------------------------------- internals

    private UserProfile NewProfile(ProfileKind kind, string name, string nickname, string? avatar)
    {
        var seed = Ed25519.GenerateSeed();
        try
        {
            return new UserProfile
            {
                Id = Ids.New(),
                Kind = kind,
                Name = name,
                Nickname = nickname,
                Avatar = string.IsNullOrWhiteSpace(avatar) ? (kind == ProfileKind.Domain ? "🏢" : "🙂") : avatar!,
                PublicKey = Convert.ToBase64String(Ed25519.GetPublicKey(seed)),
                ProtectedSeed = Convert.ToBase64String(_protector.Protect(seed)),
                CreatedUtc = _now(),
            };
        }
        finally { CryptographicOperations.ZeroMemory(seed); }
    }

    private static void SetPin(UserProfile p, string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        p.PinSalt = Convert.ToBase64String(salt);
        p.PinHash = Convert.ToBase64String(Hash(pin, salt));
    }

    private static bool VerifyPin(UserProfile p, string? pin)
    {
        if (pin is null || p.PinSalt is null || p.PinHash is null) return false;
        var actual = Hash(pin, Convert.FromBase64String(p.PinSalt));
        return CryptographicOperations.FixedTimeEquals(actual, Convert.FromBase64String(p.PinHash));
    }

    private static byte[] Hash(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, 100_000, HashAlgorithmName.SHA256, 32);

    private Store Load()
    {
        if (!File.Exists(_path)) return new Store();
        try { return JsonSerializer.Deserialize<Store>(File.ReadAllText(_path)) ?? new Store(); }
        catch (JsonException)
        {
            File.Move(_path, _path + ".bad", overwrite: true);
            return new Store();
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_store, Json));
        File.Move(tmp, _path, overwrite: true);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
