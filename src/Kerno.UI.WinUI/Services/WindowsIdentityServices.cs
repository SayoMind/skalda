using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Kerno.Core.Diagnostics;
using Kerno.Core.Identity;

namespace Kerno.UI.WinUI.Services;

/// <summary>Protects the Ed25519 seed with the Windows account (DPAPI, current user): only this Windows user on this PC can read it.</summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = "Kerno.Identity.v1"u8.ToArray();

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

    private const int NameDisplay = 3, NameUserPrincipal = 8;

    public DomainInfo GetDomainInfo()
    {
        try
        {
            if (NetGetJoinInformation(null, out var buffer, out var status) != 0) return new DomainInfo(false, null);
            try
            {
                if (status != NetSetupDomainName) return new DomainInfo(false, null);
                return new DomainInfo(true, DnsName() ?? Marshal.PtrToStringUni(buffer));
            }
            finally { NetApiBufferFree(buffer); }
        }
        catch (Exception ex)
        {
            Log.Warning("Could not read the domain membership of this PC", ex);
            return new DomainInfo(false, null);
        }
    }

    private static string? DnsName()
    {
        try { return System.DirectoryServices.ActiveDirectory.Domain.GetComputerDomain().Name; }
        catch (Exception ex)
        {
            // ActiveDirectoryObjectNotFoundException when the controller cannot be reached: the NetBIOS name is enough to show
            Log.Info($"The DNS name of the domain is not available: {ex.GetType().Name}: {ex.Message}");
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

            var groups = new List<string>();
            if (id.Groups is not null)
                foreach (var g in id.Groups)
                {
                    try { groups.Add(g.Translate(typeof(NTAccount)).Value); }
                    catch (Exception) { /* a group the domain controller could not resolve right now */ }
                }
            var details = Lookup(null, null, IdentityType.Sid, id.User.Value);
            return new DomainUser(id.Name, details?.Upn ?? Win32Name(NameUserPrincipal), details?.Display ?? Win32Name(NameDisplay) ?? parts[1], id.User.Value,
                groups.Count > 0 ? groups.Order(StringComparer.OrdinalIgnoreCase).ToList() : details?.Groups ?? []);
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
            return new DomainUser(name.Canonical, details?.Upn ?? name.UserPrincipalName, details?.Display ?? name.UserName, sid, details?.Groups ?? []);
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

    private static string? Translate(DomainAccountName name)
    {
        try { return new NTAccount(name.Domain!, name.UserName).Translate(typeof(SecurityIdentifier)).Value; }
        catch (Exception) { return null; }
    }

    private sealed record Found(string? Display, string? Upn, string Sid, List<string> Groups);

    /// <summary>Reads display name, UPN and direct groups from the directory; null when it cannot be reached.</summary>
    private static Found? Lookup(string? domain, (string User, string Password)? credentials, IdentityType type, string identity)
    {
        try
        {
            using var context = domain is null ? new PrincipalContext(ContextType.Domain)
                : credentials is { } c ? new PrincipalContext(ContextType.Domain, domain, c.User, c.Password)
                : new PrincipalContext(ContextType.Domain, domain);
            using var user = UserPrincipal.FindByIdentity(context, type, identity);
            if (user?.Sid is null) return null;
            var groups = new List<string>();
            try
            {
                foreach (var g in user.GetGroups())
                    using (g) groups.Add(g.SamAccountName is { } sam ? $"{(domain ?? user.Context.Name).Split('.')[0].ToUpperInvariant()}\\{sam}" : g.Name);
            }
            catch (Exception ex) { Log.Info($"Group membership is not available: {ex.Message}"); }
            return new Found(user.DisplayName ?? user.Name, user.UserPrincipalName, user.Sid.Value, groups.Order(StringComparer.OrdinalIgnoreCase).ToList());
        }
        catch (Exception ex)
        {
            Log.Info($"Directory lookup of {identity} failed: {ex.GetType().Name}: {ex.Message}");
            return null;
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
