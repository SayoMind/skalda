using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Skalda.Core.Diagnostics;
using Skalda.Core.Identity;

namespace Skalda.UI.WinUI.Services;

/// <summary>Protects the Ed25519 seed with the Windows account (DPAPI, current user): only this Windows user on this PC can read it.</summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = "Skalda.Identity.v1"u8.ToArray();

    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}

/// <summary>
/// Windows / Samba Active Directory access. Domain membership comes from <c>NetGetJoinInformation</c>; the current
/// user (SID, groups) from the Windows token, so a domain logon signs in without a password (Kerberos or NTLM was
/// already done by Windows). Typed credentials are checked with <see cref="PrincipalContext.ValidateCredentials(string,string,ContextOptions)"/>
/// (Negotiate: Kerberos, falling back to NTLM) and are never stored.
/// <para>
/// Every call can block on the network for a long time and can fail in many ways (no domain controller, DNS, LDAP, COM,
/// a machine that is not in a domain at all). The callers run it on a worker thread with a time limit; this class turns
/// every failure into an <see cref="IdentityException"/> with a code and writes the details to the log. It never lets a
/// raw exception escape.
/// </para>
/// </summary>
public sealed class WindowsDomainProvider : IDomainProvider
{
    private const int NetSetupDomainName = 3;

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetGetJoinInformation(string? server, out IntPtr name, out int status);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    [DllImport("secur32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserNameEx(int nameFormat, char[] name, ref int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetComputerNameEx(int nameType, char[]? buffer, ref int size);

    private const int ComputerNameDnsDomain = 2;
    private const int NameDisplay = 3, NameUserPrincipal = 8;

    public DomainInfo GetDomainInfo()
    {
        try
        {
            if (NetGetJoinInformation(null, out var buffer, out var status) != 0) return new DomainInfo(false, null);
            try
            {
                if (status != NetSetupDomainName) return new DomainInfo(false, null);
                // Read local DNS domain name strictly from OS registry/LSA without contacting any AD DC over the network
                // (prevents 18–20 s ActiveDirectoryServerDownException / AuthenticationException hangs on home Wi-Fi or VPN).
                return new DomainInfo(true, LocalDnsDomainName() ?? Marshal.PtrToStringUni(buffer));
            }
            finally { NetApiBufferFree(buffer); }
        }
        catch (Exception ex)
        {
            Log.Info($"Could not read local domain membership: {ex.GetType().Name}: {ex.Message}");
            return new DomainInfo(false, null);
        }
    }

    private static string? LocalDnsDomainName()
    {
        try
        {
            var size = 0;
            GetComputerNameEx(ComputerNameDnsDomain, null, ref size);
            if (size <= 1) return null;
            var buf = new char[size];
            if (!GetComputerNameEx(ComputerNameDnsDomain, buf, ref size) || size <= 0) return null;
            var dns = new string(buf, 0, size).Trim();
            return dns.Length > 0 ? dns : null;
        }
        catch
        {
            return null;
        }
    }

    public DomainUser? GetCurrentUser()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            if (id.User is null || id.IsAnonymous || id.IsGuest) return null;
            var parts = id.Name.Split('\\');
            if (parts.Length != 2 || parts[0].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return null; // local account
            if (!SecurityId.TryParse(id.User.Value, out var sid) || !sid!.IsDomainOrMachine) return null;

            // The logon token lists real domain groups next to technical tokens (NT AUTHORITY\…, BUILTIN\…, Everyone,
            // CONSOLE LOGON, the integrity label…). The SID tells them apart: only S-1-5-21-<domain>-… can be a directory group.
            var groups = new List<string>();
            var system = new List<string>();
            if (id.Groups is not null)
                foreach (var g in id.Groups)
                {
                    string name;
                    try { name = g.Translate(typeof(NTAccount)).Value; }
                    catch (Exception) { name = g.Value; /* a group the domain controller could not resolve right now */ }
                    (GroupClassifier.IsSystemToken(name, g.Value, Environment.MachineName) ? system : groups).Add(name);
                }
            var details = Lookup(null, null, IdentityType.Sid, id.User.Value);
            return new DomainUser(id.Name, details?.Upn ?? Win32Name(NameUserPrincipal), details?.Display ?? Win32Name(NameDisplay) ?? parts[1], id.User.Value,
                groups.Count > 0 ? groups.Order(StringComparer.OrdinalIgnoreCase).ToList() : details?.Groups ?? [])
            {
                SystemGroups = system.Order(StringComparer.OrdinalIgnoreCase).ToList(),
                Details = details?.Details,
                Photo = details?.Photo,
            };
        }
        catch (IdentityException) { throw; }
        catch (Exception ex)
        {
            Log.Error("Reading the current Windows domain user failed", ex);
            throw new IdentityException(IdentityException.DomainError, $"{ex.GetType().Name}: {ex.Message}", ex);
        }
    }

    public DomainUser? Authenticate(string login, string password, string? server = null)
    {
        if (!DomainAccountName.TryParse(login, out var name) || name!.Domain is null)
            throw new IdentityException(IdentityException.LoginFormat, "Enter the login as user@domain.local or DOMAIN\\user.");
        var target = server ?? name.Domain;
        try
        {
            using var context = new PrincipalContext(ContextType.Domain, target);
            var user = name.Form == AccountNameForm.UserPrincipalName ? name.UserPrincipalName! : name.UserName;
            if (!context.ValidateCredentials(user, password, ContextOptions.Negotiate)) return null;
            var details = name.Form == AccountNameForm.UserPrincipalName
                ? Lookup(target, (name.UserPrincipalName!, password), IdentityType.UserPrincipalName, name.UserPrincipalName!)
                : Lookup(target, (name.UserName, password), IdentityType.SamAccountName, name.UserName);
            var sid = details?.Sid ?? Translate(name);
            if (sid is null)
                throw new IdentityException(IdentityException.DomainError, $"The account {name.Canonical} was accepted, but its SID could not be read.");
            return new DomainUser(name.Canonical, details?.Upn ?? name.UserPrincipalName, details?.Display ?? name.UserName, sid, details?.Groups ?? [])
            {
                Details = details?.Details,
                Photo = details?.Photo,
            };
        }
        catch (IdentityException) { throw; }
        catch (PrincipalServerDownException ex)
        {
            Log.Warning($"The domain controller for '{target}' cannot be reached", ex);
            throw new IdentityException(IdentityException.Unreachable, ex.Message, ex);
        }
        catch (System.DirectoryServices.ActiveDirectory.ActiveDirectoryObjectNotFoundException ex)
        {
            Log.Warning($"The domain '{target}' was not found", ex);
            throw new IdentityException(IdentityException.Unreachable, ex.Message, ex);
        }
        catch (System.DirectoryServices.Protocols.LdapException ex)
        {
            Log.Warning($"LDAP error while signing in to '{target}'", ex);
            throw new IdentityException(IdentityException.Unreachable, ex.Message, ex);
        }
        catch (Exception ex)
        {
            // COMException, PrincipalOperationException, PlatformNotSupportedException, AuthenticationException, ArgumentException…
            Log.Error($"Domain sign-in to '{target}' failed", ex);
            throw new IdentityException(IdentityException.DomainError, $"{ex.GetType().Name}: {ex.Message}", ex);
        }
    }

    /// <summary>Reads a known account again with the credentials of the Windows session (attributes, groups, photo).</summary>
    public DomainUser? Lookup(string domainAccount) => Lookup(domainAccount, CancellationToken.None);

    public DomainUser? Lookup(string domainAccount, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!DomainAccountName.TryParse(domainAccount, out var name) || name!.Domain is null)
            throw new IdentityException(IdentityException.LoginFormat, $"'{domainAccount}' is not a domain account.");
        try
        {
            // the session's own domain first (Kerberos), then the domain part of the account name
            var details = Lookup(null, null, IdentityType.SamAccountName, name.UserName, token)
                ?? Lookup(name.Domain, null, IdentityType.SamAccountName, name.UserName, token);
            token.ThrowIfCancellationRequested();
            if (details is null)
            {
                // Lookup swallows errors; tell "not found" from "cannot reach the domain controller"
                using var probe = new PrincipalContext(ContextType.Domain, name.Domain);
                _ = probe.ConnectedServer;
                return null;
            }
            return new DomainUser(name.Canonical, details.Upn, details.Display ?? name.UserName, details.Sid, details.Groups)
            {
                Details = details.Details,
                Photo = details.Photo,
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (IdentityException) { throw; }
        catch (PrincipalServerDownException ex)
        {
            Log.Warning($"The domain controller for '{name.Domain}' cannot be reached", ex);
            throw new IdentityException(IdentityException.Unreachable, ex.Message, ex);
        }
        catch (Exception ex)
        {
            Log.Warning($"Reading {domainAccount} from the directory failed", ex);
            throw new IdentityException(IdentityException.Unreachable, $"{ex.GetType().Name}: {ex.Message}", ex);
        }
    }

    private static string? Translate(DomainAccountName name)
    {
        try { return new NTAccount(name.Domain!, name.UserName).Translate(typeof(SecurityIdentifier)).Value; }
        catch (Exception) { return null; }
    }

    private sealed record Found(string? Display, string? Upn, string Sid, List<string> Groups, DirectoryDetails? Details, byte[]? Photo);

    /// <summary>Reads display name, UPN and direct groups from the directory; null when it cannot be reached.</summary>
    private static Found? Lookup(string? domain, (string User, string Password)? credentials, IdentityType type, string identity, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            using var context = domain is null ? new PrincipalContext(ContextType.Domain)
                : credentials is { } c ? new PrincipalContext(ContextType.Domain, domain, c.User, c.Password)
                : new PrincipalContext(ContextType.Domain, domain);
            token.ThrowIfCancellationRequested();
            using var user = UserPrincipal.FindByIdentity(context, type, identity);
            token.ThrowIfCancellationRequested();
            if (user?.Sid is null) return null;
            var groups = new List<string>();
            try
            {
                foreach (var g in user.GetGroups())
                    using (g)
                    {
                        token.ThrowIfCancellationRequested();
                        var label = g.SamAccountName is { } sam ? $"{(domain ?? user.Context.Name).Split('.')[0].ToUpperInvariant()}\\{sam}" : g.Name;
                        if (!GroupClassifier.IsSystemToken(label, g.Sid?.Value)) groups.Add(label);
                    }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Log.Info($"Group membership is not available: {ex.Message}"); }
            token.ThrowIfCancellationRequested();
            var (details, photo) = Attributes(user);
            return new Found(details?.DisplayName ?? user.DisplayName ?? user.Name, user.UserPrincipalName, user.Sid.Value,
                groups.Order(StringComparer.OrdinalIgnoreCase).ToList(), details, photo);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Info($"Directory lookup of {identity} failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// displayName / cn, mail, title, department, company, telephoneNumber, mobile, physicalDeliveryOfficeName and the
    /// photo (thumbnailPhoto, else jpegPhoto) of a user. Samba AD and Active Directory use the same attribute names.
    /// </summary>
    private static (DirectoryDetails? Details, byte[]? Photo) Attributes(UserPrincipal user)
    {
        try
        {
            if (user.GetUnderlyingObject() is not System.DirectoryServices.DirectoryEntry entry) return (null, null);
            string? Text(string attribute) => entry.Properties.Contains(attribute) && entry.Properties[attribute].Value is { } v ? v.ToString()?.Trim() : null;
            byte[]? Bytes(string attribute) => entry.Properties.Contains(attribute) && entry.Properties[attribute].Value is byte[] b && b.Length > 0 ? b : null;
            var details = new DirectoryDetails(Text("displayName") ?? Text("cn"), Text("mail"), Text("title"), Text("department"), Text("company"),
                Text("telephoneNumber"), Text("mobile"), Text("physicalDeliveryOfficeName"));
            // a photo larger than 1 MB is not a thumbnail: skip it rather than bloat the profile folder
            var photo = Bytes("thumbnailPhoto") ?? Bytes("jpegPhoto");
            return (details, photo is { Length: <= 1_048_576 } ? photo : null);
        }
        catch (Exception ex)
        {
            Log.Info($"Directory attributes of {user.SamAccountName} are not available: {ex.GetType().Name}: {ex.Message}");
            return (null, null);
        }
    }

    private static string? Win32Name(int format)
    {
        try
        {
            var size = 256;
            var buffer = new char[size];
            return GetUserNameEx(format, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        catch (Exception) { return null; }
    }
}
