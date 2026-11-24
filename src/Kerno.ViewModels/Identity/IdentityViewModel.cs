using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kerno.Core.Diagnostics;
using Kerno.Core.Identity;
using Kerno.Core.Localization;

namespace Kerno.ViewModels.Identity;

/// <summary>One profile in the list on the Accounts page.</summary>
public sealed record ProfileItem(string Id, string Avatar, string Title, string Subtitle, bool IsCurrent, bool IsDomain, bool HasPin);

/// <summary>
/// Who is using Kerno: the sign-in status shown in the sidebar and the Accounts page (local profiles, the current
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
        _service.Changed += (_, _) => OnUi(Reload);
        Reload();
        DomainInfoLoaded = LoadDomainInfoAsync();
    }

    private readonly SynchronizationContext? _ui;

    private void OnUi(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui) action();
        else _ui.Post(_ => action(), null);
    }

    public IIdentityService Service => _service;
    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    /// <summary>Longest wait for the directory before the sign-in is reported as timed out.</summary>
    public TimeSpan DomainTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Completes when the domain membership was read (in the background, it can take seconds).</summary>
    public Task DomainInfoLoaded { get; }

    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial string Avatar { get; set; } = "👤";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUser))] public partial string CurrentName { get; set; } = "";
    [ObservableProperty] public partial string CurrentDetails { get; set; } = "";
    [ObservableProperty] public partial bool IsDomainUser { get; set; }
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
        try { DomainInfo = await Task.Run(_service.GetDomainInfo).WaitAsync(DomainTimeout); }
        catch (Exception ex)
        {
            Log.Warning("Reading the domain membership failed or timed out", ex);
            DomainInfo = new DomainInfo(false, null);
        }
        _domainChecked = true;
        RefreshDomainText();
    }

    /// <summary>Re-reads the profiles and re-translates the status line (also after a language switch).</summary>
    public void Reload()
    {
        var cur = _service.Current;
        Profiles.Clear();
        foreach (var p in _service.Profiles)
            Profiles.Add(new ProfileItem(p.Id, p.Avatar, p.DisplayName, Subtitle(p), p.Id == cur?.Id, p.Kind == ProfileKind.Domain, p.HasPin));
        if (cur is null)
        {
            StatusText = L.T("id.statusNone");
            Avatar = "👤";
            CurrentName = "";
            CurrentDetails = "";
            IsDomainUser = false;
        }
        else
        {
            IsDomainUser = cur.Kind == ProfileKind.Domain;
            StatusText = IsDomainUser ? L.T("id.statusDomain", cur.DomainAccount ?? cur.Name) : L.T("id.statusLocal", cur.DisplayName);
            Avatar = cur.Avatar;
            CurrentName = cur.DisplayName;
            CurrentDetails = Details(cur);
        }
        OnPropertyChanged(nameof(HasUser));
        _main.Workspace.Author = _service.CurrentAuthor;
        if (_domainChecked) RefreshDomainText();
        Reloaded?.Invoke(this, EventArgs.Empty);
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
    private async Task UseWindowsAccount() => await RunDomainAsync(_service.SignInWithCurrentDomainUser);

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
            pin = await _main.Dialogs.PromptAsync(L.T("id.pinPrompt", item.Title), "");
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
