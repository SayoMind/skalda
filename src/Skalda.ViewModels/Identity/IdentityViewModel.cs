using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.Diagnostics;
using Skalda.Core.Identity;
using Skalda.Core.Localization;

namespace Skalda.ViewModels.Identity;

/// <summary>One profile in the list on the Accounts page.</summary>
public sealed record ProfileItem(string Id, string Avatar, string Title, string Subtitle, bool IsCurrent, bool IsDomain, bool HasPin, string? AvatarImage = null);

/// <summary>
/// Who is using Skalda: the sign-in status shown in the sidebar and the Accounts page (local profiles, the current
/// Windows domain user, or a domain login typed by hand). Every change is pushed to <c>Workspace.Author</c>, which
/// stamps comments and the revision log.
/// <para>
/// Directory calls run on a worker thread with a time limit (<see cref="DomainTimeout"/>) and every failure becomes a
/// translated message: a missing or unreachable domain can never close the app.
/// </para>
/// </summary>
public sealed partial class IdentityViewModel : ObservableObject
{
    public static readonly IReadOnlyList<string> Avatars =
        ["🙂", "😎", "🦊", "🐱", "🐼", "🦉", "🐢", "🌻", "🚀", "🎨", "📚", "🧠", "⚡", "🌙", "🍀", "🎧", "🏔️", "🧩", "💼", "🏢"];

    private readonly MainViewModel _main;
    private readonly IIdentityService _service;

    internal IdentityViewModel(MainViewModel main, IIdentityService service)
    {
        _main = main;
        _service = service;
        _ui = SynchronizationContext.Current;
        // sign-ins run on a worker thread and the service raises Changed there: the bound collections must change on the UI thread
        _service.Changed += ServiceChanged;
        Reload();
        DomainInfoLoaded = LoadDomainInfoAsync();
        // a domain profile opens from its cached card at once; the directory is asked again in the background
        if (_service.Current is { Kind: ProfileKind.Domain } cur && (cur.Directory is null || DateTimeOffset.UtcNow - cur.Directory.RefreshedUtc > TimeSpan.FromHours(12)))
            _ = RefreshFromDirectoryAsync(cur.Id, quiet: true);
    }

    private readonly CancellationTokenSource _lifetime = new();

    private void ServiceChanged(object? sender, EventArgs e) =>
        OnUi(() => { if (!_lifetime.IsCancellationRequested) Reload(); });

    internal void Stop()
    {
        _service.Changed -= ServiceChanged;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    public MainViewModel Main => _main;

    private readonly SynchronizationContext? _ui;

    private void OnUi(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui) action();
        else _ui.Post(_ => action(), null);
    }

    private Task OnUiAsync(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui) { action(); return Task.CompletedTask; }
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(_ => { try { action(); tcs.TrySetResult(); } catch (Exception ex) { tcs.TrySetException(ex); } }, null);
        return tcs.Task;
    }

    public IIdentityService Service => _service;
    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    /// <summary>Longest wait for interactive directory sign-in before timing out.</summary>
    public TimeSpan DomainTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Strict short timeout (&lt;= 2.5 s) for background startup domain membership detection so startup/P2P never stalls.</summary>
    public TimeSpan StartupDomainTimeout { get; set; } = TimeSpan.FromMilliseconds(2500);

    /// <summary>Completes when the domain membership was read (in the background, it can take seconds).</summary>
    public Task DomainInfoLoaded { get; }

    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial string Avatar { get; set; } = "👤";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUser))] public partial string CurrentName { get; set; } = "";
    [ObservableProperty] public partial string CurrentDetails { get; set; } = "";
    [ObservableProperty] public partial bool IsDomainUser { get; set; }
    /// <summary>Sidebar card, first line: the display name (nickname or name), or "Not signed in".</summary>
    [ObservableProperty] public partial string CardTitle { get; set; } = "";
    /// <summary>Sidebar card, second line: the short account id (CORP\alice) or "Local profile".</summary>
    [ObservableProperty] public partial string CardSubtitle { get; set; } = "";
    /// <summary>Small badge on the avatar: a building for a domain account, a person for a local profile, empty when signed out.</summary>
    [ObservableProperty] public partial string AccountBadge { get; set; } = "";
    /// <summary>The avatar picture (uploaded or directory photo) of the person signed in, or null for an emoji.</summary>
    [ObservableProperty] public partial string? AvatarImage { get; set; }
    /// <summary>Account switcher: <c>CORP\alice · alice@example.local</c>, or the e-mail of a local profile.</summary>
    [ObservableProperty] public partial string AccountLine { get; set; } = "";
    /// <summary>Account switcher: job title · department (from the card or the directory).</summary>
    [ObservableProperty] public partial string RoleLine { get; set; } = "";
    [ObservableProperty] public partial string DomainText { get; set; } = "";
    [ObservableProperty] public partial DomainInfo DomainInfo { get; set; } = new(false, null);
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsError { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    /// <summary>Raised when the whole state (status, details, profile list) has been refreshed.</summary>
    public event EventHandler? Reloaded;

    public bool HasUser => _service.Current is not null;

    // manual domain login form
    [ObservableProperty] public partial string DomainLogin { get; set; } = "";
    /// <summary>Optional domain controller or domain name to ask (empty: the domain part of the login).</summary>
    [ObservableProperty] public partial string DomainServer { get; set; } = "";
    /// <summary>Held only until the sign-in attempt ends; never saved.</summary>
    [ObservableProperty] public partial string DomainPassword { get; set; } = "";

    private bool _domainChecked;

    private async Task LoadDomainInfoAsync()
    {
        DomainText = L.T("id.domainChecking");
        var probeTimeout = StartupDomainTimeout < DomainTimeout ? StartupDomainTimeout : DomainTimeout;
        try
        {
            var info = await Task.Run(_service.GetDomainInfo).WaitAsync(probeTimeout).ConfigureAwait(false);
            await OnUiAsync(() => DomainInfo = info).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Info($"Background domain membership check skipped ({ex.GetType().Name}: {ex.Message})");
            await OnUiAsync(() => DomainInfo = new DomainInfo(false, null)).ConfigureAwait(false);
        }
        await OnUiAsync(() =>
        {
            _domainChecked = true;
            RefreshDomainText();
        }).ConfigureAwait(false);
    }

    /// <summary>Re-reads the profiles and re-translates the status line (also after a language switch).</summary>
    private string? _lastUserId;
    private bool _loaded;

    public void Reload()
    {
        var cur = _service.Current;
        // another person signed in (or nobody now): their own vault opens, see MainViewModel.UserSwitchRequested
        var changed = _loaded && cur?.Id != _lastUserId;
        _lastUserId = cur?.Id;
        _loaded = true;
        Profiles.Clear();
        foreach (var p in _service.Profiles)
            Profiles.Add(new ProfileItem(p.Id, p.Avatar, p.DisplayName, Subtitle(p), p.Id == cur?.Id, p.Kind == ProfileKind.Domain, p.HasPin, _service.AvatarImagePath(p, small: true)));
        if (cur is null)
        {
            StatusText = L.T("id.statusNone");
            Avatar = "👤";
            CurrentName = "";
            CurrentDetails = "";
            IsDomainUser = false;
            CardTitle = L.T("id.statusNone");
            CardSubtitle = L.T("id.cardSignIn");
            AccountBadge = "";
            AvatarImage = null;
            AccountLine = "";
            RoleLine = "";
        }
        else
        {
            IsDomainUser = cur.Kind == ProfileKind.Domain;
            StatusText = IsDomainUser ? L.T("id.statusDomain", cur.DomainAccount ?? cur.Name) : L.T("id.statusLocal", cur.DisplayName);
            Avatar = cur.Avatar;
            CurrentName = cur.DisplayName;
            CurrentDetails = Details(cur);
            CardTitle = cur.DisplayName.Length > 0 ? cur.DisplayName : cur.DomainAccount ?? cur.Name;
            CardSubtitle = IsDomainUser ? cur.DomainAccount ?? cur.UserPrincipalName ?? L.T("id.domain") : L.T("id.cardLocal");
            AccountBadge = IsDomainUser ? "\uE821" : "\uE77B";
            AvatarImage = _service.AvatarImagePath(cur);
            AccountLine = string.Join(" · ", new[] { IsDomainUser ? cur.DomainAccount : null, cur.EffectiveEmail }
                .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase));
            if (AccountLine.Length == 0) AccountLine = L.T("id.cardLocal");
            RoleLine = string.Join(" · ", new[] { cur.EffectiveTitle, cur.EffectiveDepartment }.Where(x => x.Length > 0));
        }
        OnPropertyChanged(nameof(HasUser));
        _main.Workspace.Author = _service.CurrentAuthor;
        _main.SyncP2PAuthor();
        if (_domainChecked) RefreshDomainText();
        Reloaded?.Invoke(this, EventArgs.Empty);
        if (changed) _main.OnSignedInUserChanged();
    }

    private static string Subtitle(UserProfile p) =>
        p.Kind == ProfileKind.Domain ? $"{L.T("id.domain")} · {p.DomainAccount}" : L.T("id.local");

    private static string Details(UserProfile p)
    {
        var lines = new List<string>();
        if (p.Kind == ProfileKind.Domain)
        {
            lines.Add(p.DomainAccount ?? "");
            if (p.UserPrincipalName is not null) lines.Add(p.UserPrincipalName);
            if (p.Sid is not null) lines.Add(L.T("id.sid", p.Sid));
            if (p.EffectiveTitle.Length > 0) lines.Add(string.Join(" · ", new[] { p.EffectiveTitle, p.EffectiveDepartment }.Where(x => x.Length > 0)));
            if (p.Groups.Count > 0) lines.Add(L.T("id.groups", string.Join(", ", p.Groups.Take(12)) + (p.Groups.Count > 12 ? "…" : "")));
        }
        return string.Join("\n", lines.Where(l => l.Length > 0));
    }

    private void RefreshDomainText() =>
        DomainText = DomainInfo.IsJoined ? L.T("id.domainJoined", DomainInfo.DomainName ?? "") : L.T("id.domainNotJoined");

    /// <summary>Opens the "new local profile" form, creates the profile (with its key pair) and signs in with it.</summary>
    [RelayCommand]
    private async Task CreateLocal()
    {
        var form = await _main.Dialogs.ShowProfileFormAsync(Avatars);
        if (form is null) return;
        Run(() =>
        {
            var p = _service.CreateLocalProfile(form.Name, form.Nickname, form.Avatar, form.Pin);
            Say(L.T("id.signedIn", p.DisplayName));
        });
    }

    [RelayCommand]
    private async Task UseWindowsAccount()
    {
        // the Windows session's account already has a profile: switch now, refresh from the directory in the background
        var account = $"{Environment.UserDomainName}\\{Environment.UserName}";
        if (_service.Profiles.FirstOrDefault(p => p.Kind == ProfileKind.Domain && string.Equals(p.DomainAccount, account, StringComparison.OrdinalIgnoreCase)) is { } cached)
        {
            Run(() =>
            {
                if (_service.Current?.Id != cached.Id) _service.SwitchTo(cached.Id);
                Say(L.T("id.signedIn", cached.DisplayName));
            });
            _ = RefreshFromDirectoryAsync(cached.Id, quiet: true);
            return;
        }
        await RunDomainAsync(_service.SignInWithCurrentDomainUser);
        if (_service.Current is { Kind: ProfileKind.Domain } p) _ = RefreshFromDirectoryAsync(p.Id, quiet: true);
    }

    /// <summary>
    /// Reads a domain profile again from the directory on a worker thread, with the usual time limit. The cached card
    /// stays when the domain controller cannot be reached. <paramref name="quiet"/>: no message (background refresh).
    /// </summary>
    public async Task<bool> RefreshFromDirectoryAsync(string profileId, bool quiet)
    {
        if (_lifetime.IsCancellationRequested) return false;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = request.Token;
        try
        {
            await Task.Run(() => _service.RefreshFromDirectory(profileId, token), token).WaitAsync(DomainTimeout, token);
            await OnUiAsync(() => { if (!token.IsCancellationRequested && !_main.IsDisposed) Reload(); });
            return !token.IsCancellationRequested;
        }
        catch (Exception) when (token.IsCancellationRequested) { return false; }
        catch (Exception ex)
        {
            request.Cancel();
            Log.Warning($"Refreshing the profile from the directory failed ({(quiet ? "background" : "asked")})", ex);
            var text = ex switch
            {
                IdentityException ie => Describe(ie),
                TimeoutException => L.T("id.err.Timeout", Math.Max(1, (int)Math.Ceiling(DomainTimeout.TotalSeconds)).ToString()),
                _ => L.T("id.err.DomainError", ex.Message),
            };
            if (!quiet) OnUi(() => { if (!_lifetime.IsCancellationRequested) Say(text, true); });
            return false;
        }
    }

    /// <summary>Opens the profile editor for the person signed in.</summary>
    [RelayCommand]
    private async Task EditProfile()
    {
        if (_service.Current is not { } p) { await CreateLocal(); return; }
        using var editor = new ProfileEditorViewModel(this, _service, p);
        await _main.Dialogs.ShowProfileEditorAsync(editor);
    }

    /// <summary>"Sign in to the domain" in the account switcher: the Windows account when the PC is in a domain, else the form in Settings.</summary>
    [RelayCommand]
    private async Task SignInToDomain()
    {
        await DomainInfoLoaded;
        if (DomainInfo.IsJoined) await UseWindowsAccount();
        else _main.Settings.Open(Settings.SettingsCategoryId.Accounts);
    }

    [RelayCommand]
    private async Task SignInDomain()
    {
        var login = DomainLogin;
        var password = DomainPassword;
        var server = DomainServer;
        DomainPassword = ""; // do not keep it around while the directory answers
        await RunDomainAsync(() => _service.SignInWithDomainCredentials(login, password, server));
    }

    [RelayCommand]
    private async Task Switch(ProfileItem? item)
    {
        if (item is null || item.IsCurrent) return;
        string? pin = null;
        if (item.HasPin)
        {
            pin = await _main.Dialogs.PromptPinAsync(
                L.T("id.pinPrompt", item.Title),
                candidate => _service.VerifyPin(item.Id, candidate) ? null : L.T("id.err.WrongPassword"));
            if (pin is null) return;
        }
        Run(() =>
        {
            _service.SwitchTo(item.Id, pin);
            Say(L.T("id.signedIn", item.Title));
        });
    }

    [RelayCommand]
    private async Task Delete(ProfileItem? item)
    {
        if (item is null) return;
        if (!await _main.Dialogs.ConfirmAsync(L.T("common.delete"), L.T("id.deleteConfirm", item.Title), L.T("common.delete"))) return;
        Run(() => _service.DeleteProfile(item.Id));
    }

    [RelayCommand] private void SignOut() => Run(_service.SignOut);

    private void Say(string text, bool error = false)
    {
        Message = text;
        IsError = error;
    }

    /// <summary>The translated text for a failure (the raw message is in the log).</summary>
    public static string Describe(IdentityException ex)
    {
        var key = "id.err." + ex.Code;
        var text = L.T(key, ex.Message);
        return text == key ? ex.Message : text;
    }

    private void Run(Action action)
    {
        Message = null;
        try { action(); }
        catch (IdentityException ex) { Say(Describe(ex), true); }
        catch (Exception ex)
        {
            Log.Error("A profile action failed", ex);
            Say(L.T("id.err.DomainError", ex.Message), true);
        }
    }

    private async Task RunDomainAsync(Func<UserProfile> action)
    {
        Message = null;
        IsBusy = true;
        try
        {
            // directory calls can take seconds (network, Kerberos) or hang: keep the UI responsive and give up after a while
            var p = await Task.Run(action).WaitAsync(DomainTimeout);
            Reload(); // back on the UI thread: the status and Workspace.Author are current before the message appears
            Say(L.T("id.signedIn", p.DisplayName));
        }
        catch (IdentityException ex)
        {
            Log.Warning($"Domain sign-in refused: {ex.Code}", ex);
            Say(Describe(ex), true);
        }
        catch (TimeoutException ex)
        {
            Log.Warning($"Domain sign-in timed out after {DomainTimeout.TotalSeconds:0} s", ex);
            Say(L.T("id.err.Timeout", Math.Max(1, (int)Math.Ceiling(DomainTimeout.TotalSeconds)).ToString()), true);
        }
        catch (Exception ex)
        {
            Log.Error("Domain sign-in failed", ex);
            Say(L.T("id.err.DomainError", ex.Message), true);
        }
        finally { IsBusy = false; }
    }
}
