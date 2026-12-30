using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Skalda.Core.Identity;

public enum ProfileKind { Local, Domain }

/// <summary>Who made an edit or comment. Carried by the workspace and stamped on every revision and comment.</summary>
public sealed record AuthorInfo(string Id, string Name, string? DomainAccount = null, string? PublicKey = null, Func<byte[], byte[]>? Sign = null)
{
    public static readonly AuthorInfo Anonymous = new("local-anonymous", "Local user");
}

/// <summary>A person who can use Skalda on this PC: a local profile or a (Samba) Active Directory user.</summary>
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
    /// <summary>Real directory groups (security and distribution groups of the domain), sorted.</summary>
    public List<string> Groups { get; set; } = [];
    /// <summary>Technical tokens of the Windows logon (NT AUTHORITY\…, BUILTIN\…, Everyone, console logon…), kept apart.</summary>
    public List<string> SystemGroups { get; set; } = [];
    /// <summary>The last answer of the directory (cached, so a domain profile opens without the domain controller).</summary>
    public DirectorySnapshot? Directory { get; set; }

    // contact card, entered by the user (for a domain profile: on top of the directory values)
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string About { get; set; } = "";
    public string Title { get; set; } = "";
    public string Department { get; set; } = "";
    public string Company { get; set; } = "";
    public string Email { get; set; } = "";
    public string WorkPhone { get; set; } = "";
    public string PersonalPhone { get; set; } = "";
    public string Messenger { get; set; } = "";
    public string Website { get; set; } = "";

    /// <summary>What the avatar shows: <see cref="AvatarKinds"/>.</summary>
    public string AvatarKind { get; set; } = AvatarKinds.Emoji;
    /// <summary>True once the user picked an avatar themselves: a directory photo then never replaces it.</summary>
    public bool AvatarChosen { get; set; }
    /// <summary>SHA-256 (hex) of the uploaded 256×256 photo; the files live in <c>avatars/&lt;id&gt;/</c> next to profiles.json.</summary>
    public string? PhotoHash { get; set; }
    /// <summary>The directory photo (thumbnailPhoto / jpegPhoto) was cached as <c>avatars/&lt;id&gt;/directory.jpg</c>.</summary>
    public bool HasDirectoryPhoto { get; set; }
    /// <summary>Ed25519 public key, base64.</summary>
    public string PublicKey { get; set; } = "";
    /// <summary>The private seed protected by the platform (DPAPI on Windows), base64.</summary>
    public string ProtectedSeed { get; set; } = "";
    public string? PinSalt { get; set; }
    public string? PinHash { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }

    [JsonIgnore] public bool HasPin => PinHash is not null;
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Nickname) ? Name : Nickname;

    // effective values: what the user typed, else what the directory says
    [JsonIgnore] public string EffectiveTitle => Pick(Title, Directory?.Title);
    [JsonIgnore] public string EffectiveDepartment => Pick(Department, Directory?.Department);
    [JsonIgnore] public string EffectiveCompany => Pick(Company, Directory?.Company);
    [JsonIgnore] public string EffectiveEmail => Pick(Email, Directory?.Mail, UserPrincipalName);
    [JsonIgnore] public string EffectivePhone => Pick(WorkPhone, Directory?.Phone, Directory?.Mobile);

    private static string Pick(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";
}

/// <summary>Which picture a profile shows.</summary>
public static class AvatarKinds
{
    public const string Emoji = "emoji", Photo = "photo", Directory = "directory";
}

/// <summary>The directory attributes of a user (Active Directory or Samba AD), as last read.</summary>
public sealed class DirectorySnapshot
{
    public string? DisplayName { get; set; }
    public string? Mail { get; set; }
    public string? Title { get; set; }
    public string? Department { get; set; }
    public string? Company { get; set; }
    public string? Phone { get; set; }
    public string? Mobile { get; set; }
    public string? Office { get; set; }
    public DateTimeOffset RefreshedUtc { get; set; }
}

public sealed record DomainInfo(bool IsJoined, string? DomainName);

/// <summary>What the domain tells us about a user.</summary>
public sealed record DomainUser(string DomainAccount, string? UserPrincipalName, string DisplayName, string Sid, IReadOnlyList<string> Groups)
{
    /// <summary>Directory attributes (null when the directory could not be asked, e.g. offline).</summary>
    public DirectoryDetails? Details { get; init; }
    /// <summary>thumbnailPhoto / jpegPhoto bytes, when the directory has a photo.</summary>
    public byte[]? Photo { get; init; }
    /// <summary>Technical logon tokens already separated by the provider (it may also leave them in <see cref="Groups"/>).</summary>
    public IReadOnlyList<string> SystemGroups { get; init; } = [];
}

/// <summary>displayName/cn, mail, title, department, company, telephoneNumber, mobile, physicalDeliveryOfficeName.</summary>
public sealed record DirectoryDetails(string? DisplayName, string? Mail, string? Title, string? Department, string? Company, string? Phone, string? Mobile, string? Office);

/// <summary>Windows (or other) access to the directory. Implemented in the platform layer.</summary>
public interface IDomainProvider
{
    DomainInfo GetDomainInfo();
    /// <summary>The Windows account running Skalda, when the PC is in a domain and the user signed in with a domain account.</summary>
    DomainUser? GetCurrentUser();
    /// <summary>
    /// Checks a login (<c>user@domain.local</c> or <c>DOMAIN\user</c>) and password against the directory. <paramref name="server"/>
    /// names a domain controller or domain to ask (null: the domain of the login). Returns null when the password is rejected;
    /// throws <see cref="IdentityException"/> when the directory cannot be asked.
    /// </summary>
    DomainUser? Authenticate(string login, string password, string? server = null);

    /// <summary>
    /// Reads a known account again (attributes, groups, photo) with the credentials of the Windows session. Null when the
    /// account is not found; throws <see cref="IdentityException"/> when the directory cannot be reached.
    /// </summary>
    DomainUser? Lookup(string domainAccount) => null;
    DomainUser? Lookup(string domainAccount, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Lookup(domainAccount);
    }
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
    bool VerifyPin(string profileId, string? pin);
    void SignOut();
    void DeleteProfile(string profileId);
    AuthorInfo CurrentAuthor { get; }
    byte[] Sign(byte[] data);

    /// <summary>Changes a profile's card (name, nickname, contacts, emoji avatar…) and saves it.</summary>
    void UpdateProfile(string profileId, Action<UserProfile> edit);
    /// <summary>Stores an uploaded photo (already cropped: 256×256 and 64×64 PNG) and shows it as the avatar.</summary>
    void SetPhoto(string profileId, byte[] png256, byte[] png64);
    /// <summary>Back to the emoji avatar (<paramref name="useDirectoryPhoto"/>: to the directory photo, when there is one).</summary>
    void ResetPhoto(string profileId, bool useDirectoryPhoto);
    /// <summary>The picture file the avatar shows, or null for an emoji avatar.</summary>
    string? AvatarImagePath(UserProfile profile, bool small = false);
    /// <summary>Reads a domain profile again from the directory and caches the answer. Throws <see cref="IdentityException"/> when offline.</summary>
    UserProfile RefreshFromDirectory(string profileId, CancellationToken cancellationToken = default);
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
    /// <summary>Sign-ins and directory refreshes run on worker threads: profile changes and file writes take turns.</summary>
    private readonly object _gate = new();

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
        p.AvatarChosen = !string.IsNullOrWhiteSpace(avatar);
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
        lock (_gate) return AdoptDomainUserCore(user);
    }

    private UserProfile AdoptDomainUserCore(DomainUser user)
    {
        var existing = _store.Profiles.FirstOrDefault(p => p.Kind == ProfileKind.Domain &&
            (p.Sid is not null ? p.Sid == user.Sid : string.Equals(p.DomainAccount, user.DomainAccount, StringComparison.OrdinalIgnoreCase)));
        var p = existing ?? NewProfile(ProfileKind.Domain, user.DisplayName, "", null);
        p.Name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.DomainAccount : user.DisplayName;
        p.DomainAccount = user.DomainAccount;
        p.UserPrincipalName = user.UserPrincipalName ?? p.UserPrincipalName;
        p.Sid = user.Sid;
        ApplyDirectory(p, user);
        if (existing is null) _store.Profiles.Add(p);
        _store.CurrentId = p.Id;
        Save();
        return p;
    }

    /// <summary>Groups split into real directory groups and logon tokens; attributes and photo cached when the directory answered.</summary>
    private void ApplyDirectory(UserProfile p, DomainUser user)
    {
        var (groups, system) = GroupClassifier.Split(user.Groups.Concat(user.SystemGroups), Environment.MachineName);
        if (groups.Count > 0 || system.Count > 0 || p.Groups.Count == 0) { p.Groups = groups; p.SystemGroups = system; }
        if (user.Details is { } d)
        {
            p.Directory = new DirectorySnapshot
            {
                DisplayName = d.DisplayName, Mail = d.Mail, Title = d.Title, Department = d.Department, Company = d.Company,
                Phone = d.Phone, Mobile = d.Mobile, Office = d.Office, RefreshedUtc = _now(),
            };
            if (!string.IsNullOrWhiteSpace(d.DisplayName)) p.Name = d.DisplayName!;
        }
        if (user.Photo is { Length: > 0 } photo)
        {
            var dir = AvatarDirectory(p.Id);
            System.IO.Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "directory.jpg"), photo);
            p.HasDirectoryPhoto = true;
            // the directory photo becomes the default avatar until the user picks one
            if (!p.AvatarChosen) p.AvatarKind = AvatarKinds.Directory;
        }
    }

    /// <summary><c>avatars/&lt;profile id&gt;</c> next to profiles.json.</summary>
    public string AvatarDirectory(string profileId) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_path))!, "avatars", profileId);

    public void UpdateProfile(string profileId, Action<UserProfile> edit)
    {
        var p = Find(profileId);
        // edit a copy: a rejected edit leaves the saved profile untouched
        var copy = JsonSerializer.Deserialize<UserProfile>(JsonSerializer.Serialize(p))!;
        edit(copy);
        if (string.IsNullOrWhiteSpace(copy.Name)) throw new IdentityException(IdentityException.NameRequired, "A name is required.");
        copy.Id = p.Id;
        copy.Kind = p.Kind;
        copy.PublicKey = p.PublicKey;
        copy.ProtectedSeed = p.ProtectedSeed;
        _store.Profiles[_store.Profiles.IndexOf(p)] = copy;
        Save();
    }

    public void SetPhoto(string profileId, byte[] png256, byte[] png64)
    {
        var p = Find(profileId);
        var dir = AvatarDirectory(p.Id);
        System.IO.Directory.CreateDirectory(dir);
        WriteAtomically(Path.Combine(dir, "photo-256.png"), png256);
        WriteAtomically(Path.Combine(dir, "photo-64.png"), png64);
        p.PhotoHash = Convert.ToHexString(SHA256.HashData(png256)).ToLowerInvariant();
        p.AvatarKind = AvatarKinds.Photo;
        p.AvatarChosen = true;
        Save();
    }

    public void ResetPhoto(string profileId, bool useDirectoryPhoto)
    {
        var p = Find(profileId);
        var dir = AvatarDirectory(p.Id);
        foreach (var f in new[] { "photo-256.png", "photo-64.png" })
            if (File.Exists(Path.Combine(dir, f))) File.Delete(Path.Combine(dir, f));
        p.PhotoHash = null;
        p.AvatarKind = useDirectoryPhoto && p.HasDirectoryPhoto ? AvatarKinds.Directory : AvatarKinds.Emoji;
        p.AvatarChosen = !useDirectoryPhoto;
        Save();
    }

    public string? AvatarImagePath(UserProfile profile, bool small = false)
    {
        var dir = AvatarDirectory(profile.Id);
        var path = profile.AvatarKind switch
        {
            AvatarKinds.Photo => Path.Combine(dir, small ? "photo-64.png" : "photo-256.png"),
            AvatarKinds.Directory when profile.HasDirectoryPhoto => Path.Combine(dir, "directory.jpg"),
            _ => null,
        };
        return path is not null && File.Exists(path) ? path : null;
    }

    public UserProfile RefreshFromDirectory(string profileId, CancellationToken cancellationToken = default)
    {
        var p = Find(profileId);
        if (p.Kind != ProfileKind.Domain || p.DomainAccount is null)
            throw new IdentityException(IdentityException.NotDomainAccount, "Only a domain profile has directory data.");
        if (_domain is null) throw new IdentityException(IdentityException.NotAvailable, "Domain access is not available on this platform.");
        // the network call runs outside the lock; applying the answer and writing the file take turns
        cancellationToken.ThrowIfCancellationRequested();
        var user = _domain.Lookup(p.DomainAccount, cancellationToken) ?? throw new IdentityException(IdentityException.Rejected, $"The account {p.DomainAccount} was not found in the directory.");
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            p = Find(profileId);
            ApplyDirectory(p, user);
            if (user.UserPrincipalName is not null) p.UserPrincipalName = user.UserPrincipalName;
            Save();
            return p;
        }
    }

    private UserProfile Find(string profileId) =>
        _store.Profiles.FirstOrDefault(x => x.Id == profileId) ?? throw new IdentityException(IdentityException.ProfileNotFound, "Profile not found.");

    private static void WriteAtomically(string path, byte[] data)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }

    public void SwitchTo(string profileId, string? pin = null)
    {
        var p = _store.Profiles.FirstOrDefault(x => x.Id == profileId) ?? throw new IdentityException(IdentityException.ProfileNotFound, "Profile not found.");
        if (p.HasPin && !VerifyPin(p, pin)) throw new IdentityException(IdentityException.WrongPin, "Wrong PIN.");
        _store.CurrentId = p.Id;
        Save();
    }

    public bool VerifyPin(string profileId, string? pin)
    {
        var p = _store.Profiles.FirstOrDefault(x => x.Id == profileId);
        return p is not null && (!p.HasPin || VerifyPin(p, pin));
    }

    public void SignOut()
    {
        _store.CurrentId = null;
        Save();
    }

    public void DeleteProfile(string profileId)
    {
        if (_store.Profiles.RemoveAll(p => p.Id == profileId) == 0) return;
        try { if (System.IO.Directory.Exists(AvatarDirectory(profileId))) System.IO.Directory.Delete(AvatarDirectory(profileId), true); }
        catch (IOException) { /* a picture in use: left behind, harmless */ }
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
        try
        {
            var store = JsonSerializer.Deserialize<Store>(File.ReadAllText(_path)) ?? new Store();
            foreach (var p in store.Profiles.Where(p => p.Kind == ProfileKind.Domain && p.SystemGroups.Count == 0 && p.Groups.Count > 0))
                (p.Groups, p.SystemGroups) = GroupClassifier.Split(p.Groups, Environment.MachineName);
            return store;
        }
        catch (JsonException)
        {
            File.Move(_path, _path + ".bad", overwrite: true);
            return new Store();
        }
    }

    private void Save()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_store, Json));
            File.Move(tmp, _path, overwrite: true);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
