using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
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
                var netbios = Marshal.PtrToStringUni(buffer);
                return new DomainInfo(true, DnsName() ?? netbios);
            }
            finally { NetApiBufferFree(buffer); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return new DomainInfo(false, null); }
    }

    private static string? DnsName()
    {
        try { return System.DirectoryServices.ActiveDirectory.Domain.GetComputerDomain().Name; }
        catch (Exception) { return null; } // not reachable: the NetBIOS name is enough to show
    }

    public DomainUser? GetCurrentUser()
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
                catch (IdentityNotMappedException) { /* a group the domain controller could not resolve right now */ }
            }
        var display = Win32Name(NameDisplay);
        var upn = Win32Name(NameUserPrincipal);
        var details = Lookup(null, IdentityType.Sid, id.User.Value);
        return new DomainUser(id.Name, details?.Upn ?? upn, details?.Display ?? display ?? parts[1], id.User.Value,
            groups.Count > 0 ? groups.Order(StringComparer.OrdinalIgnoreCase).ToList() : details?.Groups ?? []);
    }

    public DomainUser? Authenticate(string login, string password)
    {
        if (!DomainAccountName.TryParse(login, out var name) || name!.Domain is null) return null;
        try
        {
            using var context = new PrincipalContext(ContextType.Domain, name.Domain);
            var ok = context.ValidateCredentials(name.Form == AccountNameForm.UserPrincipalName ? name.UserPrincipalName : name.UserName, password, ContextOptions.Negotiate);
            if (!ok) return null;
            var details = name.Form == AccountNameForm.UserPrincipalName
                ? Lookup(name.Domain, IdentityType.UserPrincipalName, name.UserPrincipalName!)
                : Lookup(name.Domain, IdentityType.SamAccountName, name.UserName);
            var sid = details?.Sid ?? Translate(name);
            if (sid is null) return null;
            return new DomainUser(name.Canonical, details?.Upn ?? name.UserPrincipalName, details?.Display ?? name.UserName, sid, details?.Groups ?? []);
        }
        catch (PrincipalServerDownException) { throw new IdentityException("The domain controller cannot be reached."); }
        catch (PrincipalOperationException e) { throw new IdentityException(e.Message); }
        catch (COMException e) { throw new IdentityException(e.Message); }
    }

    private static string? Translate(DomainAccountName name)
    {
        try { return new NTAccount(name.Domain!, name.UserName).Translate(typeof(SecurityIdentifier)).Value; }
        catch (IdentityNotMappedException) { return null; }
    }

    private sealed record Found(string? Display, string? Upn, string Sid, List<string> Groups);

    /// <summary>Reads display name, UPN and direct groups from the directory; null when it cannot be reached.</summary>
    private static Found? Lookup(string? domain, IdentityType type, string identity)
    {
        try
        {
            using var context = domain is null ? new PrincipalContext(ContextType.Domain) : new PrincipalContext(ContextType.Domain, domain);
            using var user = UserPrincipal.FindByIdentity(context, type, identity);
            if (user?.Sid is null) return null;
            var groups = new List<string>();
            foreach (var g in user.GetGroups())
                using (g) groups.Add(g.SamAccountName is { } sam ? $"{domain ?? user.Context.Name}\\{sam}" : g.Name);
            return new Found(user.DisplayName ?? user.Name, user.UserPrincipalName, user.Sid.Value, groups.Order(StringComparer.OrdinalIgnoreCase).ToList());
        }
        catch (Exception e) when (e is PrincipalException or COMException or InvalidOperationException) { return null; }
    }

    private static string? Win32Name(int format)
    {
        var size = 256;
        var buffer = new char[size];
        return GetUserNameEx(format, buffer, ref size) ? new string(buffer, 0, size) : null;
    }
}
