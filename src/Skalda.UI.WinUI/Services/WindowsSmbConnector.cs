using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Skalda.Core.Diagnostics;
using Skalda.Core.Storage;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// Windows SMB / Samba share connector backed by Win32 <c>WNetAddConnection2W</c>, <c>WNetGetConnectionW</c>
/// (<c>mpr.dll</c>), and Windows Credential Manager (<c>advapi32.dll</c> <c>CredWriteW</c> / <c>CredReadW</c> / <c>CredDeleteW</c>).
/// Supports both current Windows / Samba AD SSO sessions and saved per-share credentials.
/// </summary>
internal sealed class WindowsSmbConnector : ISmbSessionConnector
{
    private const string CredentialPrefix = "Skalda:smb:";
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ResourceTypeDisk = 1;
    private const int ErrorSuccess = 0;
    private const int ErrorSessionCredentialConflict = 1219;
    private const int ErrorNotFound = 1168;

    public bool IsNetworkPath(string path) => StoragePathHelper.IsNetworkOrUncPath(path);

    public string? ResolveUncPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var norm = StoragePathHelper.Normalize(path);
        if (StoragePathHelper.IsUncPath(norm)) return norm;

        try
        {
            var root = Path.GetPathRoot(norm);
            if (string.IsNullOrWhiteSpace(root)) return null;
            var drive = root.TrimEnd('\\');
            if (drive.Length != 2 || drive[1] != ':') return null;

            var len = 512;
            var sb = new StringBuilder(len);
            var rc = WNetGetConnectionW(drive, sb, ref len);
            if (rc == 234 /* ERROR_MORE_DATA */)
            {
                sb = new StringBuilder(len);
                rc = WNetGetConnectionW(drive, sb, ref len);
            }
            if (rc == ErrorSuccess && sb.Length > 0)
            {
                var shareBase = sb.ToString().TrimEnd('\\');
                var tail = norm[root.Length..];
                return string.IsNullOrEmpty(tail) ? shareBase : Path.Combine(shareBase, tail);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { }
        return null;
    }

    public SmbConnectResult Connect(
        string remoteRoot,
        SmbCredentialMode mode,
        string? username = null,
        string? password = null,
        bool saveCredentials = false)
    {
        if (string.IsNullOrWhiteSpace(remoteRoot))
            return new SmbConnectResult(false, "Remote SMB path is empty.", null);

        var normalized = StoragePathHelper.Normalize(remoteRoot);
        var unc = ResolveUncPath(normalized);
        var targetShare = ShareRootOf(unc ?? normalized);

        if (mode == SmbCredentialMode.CurrentSession)
        {
            if (Directory.Exists(normalized))
                return new SmbConnectResult(true, null, unc);

            // Attempt SSO connection using current Windows / Samba AD token if not yet connected.
            if (targetShare is not null)
            {
                var rc = ConnectShare(targetShare, null, null);
                if (rc == ErrorSuccess)
                    return new SmbConnectResult(true, null, unc);
                return new SmbConnectResult(false, new Win32Exception(rc).Message, unc, rc);
            }
            return new SmbConnectResult(true, null, unc);
        }

        // StoredCredentials mode: use provided credentials, else look up Windows Credential Manager.
        var user = string.IsNullOrWhiteSpace(username) ? null : username.Trim();
        var pass = password;
        if (pass is null && TryReadCredential(targetShare ?? normalized, out var storedUser, out var storedPass))
        {
            user ??= storedUser;
            pass = storedPass;
        }

        if (targetShare is null)
            return new SmbConnectResult(true, null, unc);

        var code = ConnectShare(targetShare, user, pass);
        if (code == ErrorSessionCredentialConflict && Directory.Exists(normalized))
        {
            // Existing OS session already connected to this server; treat reachable folder as usable.
            code = ErrorSuccess;
        }

        if (code != ErrorSuccess)
        {
            var msg = code == ErrorSessionCredentialConflict
                ? "Windows already has an active SMB session to this server with different credentials (Error 1219)."
                : new Win32Exception(code).Message;
            Log.Warning($"WNetAddConnection2 failed for '{targetShare}': code={code} {msg}");
            return new SmbConnectResult(false, msg, unc, code);
        }

        if (saveCredentials && user is not null && pass is not null)
        {
            WriteCredential(targetShare, user, pass);
            if (!string.Equals(targetShare, normalized, StringComparison.OrdinalIgnoreCase))
                WriteCredential(normalized, user, pass);
        }

        return new SmbConnectResult(true, null, unc);
    }

    public void Disconnect(string remoteRoot)
    {
        var norm = StoragePathHelper.Normalize(remoteRoot);
        var share = ShareRootOf(ResolveUncPath(norm) ?? norm);
        if (share is not null)
            _ = WNetCancelConnection2W(share, 0, false);
    }

    public bool HasSavedCredentials(string remoteRoot)
    {
        var norm = StoragePathHelper.Normalize(remoteRoot);
        var share = ShareRootOf(ResolveUncPath(norm) ?? norm);
        return TryReadCredential(norm, out _, out _) || (share is not null && TryReadCredential(share, out _, out _));
    }

    public string? GetSavedUsername(string remoteRoot)
    {
        var norm = StoragePathHelper.Normalize(remoteRoot);
        if (TryReadCredential(norm, out var u1, out _)) return u1;
        var share = ShareRootOf(ResolveUncPath(norm) ?? norm);
        return share is not null && TryReadCredential(share, out var u2, out _) ? u2 : null;
    }

    public void DeleteSavedCredentials(string remoteRoot)
    {
        var norm = StoragePathHelper.Normalize(remoteRoot);
        CredDeleteW(CredentialPrefix + norm.ToLowerInvariant(), CredTypeGeneric, 0);
        var share = ShareRootOf(ResolveUncPath(norm) ?? norm);
        if (share is not null)
            CredDeleteW(CredentialPrefix + share.ToLowerInvariant(), CredTypeGeneric, 0);
    }

    private static string? ShareRootOf(string path)
    {
        if (!StoragePathHelper.IsUncPath(path)) return null;
        var trimmed = path.TrimStart('\\');
        var parts = trimmed.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? $@"\\{parts[0]}\{parts[1]}" : null;
    }

    private static int ConnectShare(string uncShare, string? user, string? password)
    {
        var nr = new NetResource
        {
            dwType = ResourceTypeDisk,
            lpRemoteName = uncShare,
        };
        return WNetAddConnection2W(ref nr, password, user, 0);
    }

    private static void WriteCredential(string targetKey, string username, string password)
    {
        var target = CredentialPrefix + targetKey.ToLowerInvariant();
        var secretBytes = Encoding.Unicode.GetBytes(password);
        var ptr = Marshal.AllocCoTaskMem(secretBytes.Length);
        try
        {
            Marshal.Copy(secretBytes, 0, ptr, secretBytes.Length);
            var cred = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = target,
                CredentialBlobSize = (uint)secretBytes.Length,
                CredentialBlob = ptr,
                Persist = CredPersistLocalMachine,
                UserName = username,
            };
            if (!CredWriteW(ref cred, 0))
            {
                var err = Marshal.GetLastWin32Error();
                Log.Warning($"CredWrite failed for '{target}': Win32={err}");
            }
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUnicode(ptr);
        }
    }

    private static bool TryReadCredential(string targetKey, out string? username, out string? password)
    {
        username = null;
        password = null;
        var target = CredentialPrefix + targetKey.ToLowerInvariant();
        if (!CredReadW(target, CredTypeGeneric, 0, out var credPtr))
        {
            var err = Marshal.GetLastWin32Error();
            if (err != ErrorNotFound)
                Log.Info($"CredRead for '{target}' returned Win32={err}");
            return false;
        }
        try
        {
            var cred = Marshal.PtrToStructure<NativeCredential>(credPtr);
            username = cred.UserName;
            if (cred.CredentialBlob != IntPtr.Zero && cred.CredentialBlobSize > 0)
            {
                var bytes = new byte[cred.CredentialBlobSize];
                Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
                password = Encoding.Unicode.GetString(bytes);
            }
            return true;
        }
        finally
        {
            CredFree(credPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public int dwScope;
        public int dwType;
        public int dwDisplayType;
        public int dwUsage;
        public string? lpLocalName;
        public string? lpRemoteName;
        public string? lpComment;
        public string? lpProvider;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2W(ref NetResource netResource, string? password, string? username, int flags);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetCancelConnection2W(string name, int flags, bool force);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetGetConnectionW(string localName, StringBuilder remoteName, ref int length);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(ref NativeCredential userCredential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, uint reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr cred);
}
