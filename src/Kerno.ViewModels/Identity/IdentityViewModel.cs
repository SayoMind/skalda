using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kerno.Core.Identity;
using Kerno.Core.Localization;

namespace Kerno.ViewModels.Identity;

/// <summary>One profile in the list on the Accounts page.</summary>
public sealed record ProfileItem(string Id, string Avatar, string Title, string Subtitle, bool IsCurrent, bool IsDomain, bool HasPin);

/// <summary>
/// Who is using Kerno: the sign-in status shown in the sidebar and the Accounts page (local profiles, the current
/// Windows domain user, or a domain login typed by hand). Every change is pushed to <c>Workspace.Author</c>, which
/// stamps comments and the revision log.
/// </summary>
public sealed partial class IdentityViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly IIdentityService _service;

    internal IdentityViewModel(MainViewModel main, IIdentityService service)
    {
        _main = main;
        _service = service;
        _service.Changed += (_, _) => Reload();
        Reload();
        DomainInfo = _service.GetDomainInfo();
        RefreshDomainText();
    }

    public IIdentityService Service => _service;
    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial string Avatar { get; set; } = "🙂";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUser))] public partial string CurrentName { get; set; } = "";
    [ObservableProperty] public partial string CurrentDetails { get; set; } = "";
    [ObservableProperty] public partial bool IsDomainUser { get; set; }
    [ObservableProperty] public partial string DomainText { get; set; } = "";
    [ObservableProperty] public partial DomainInfo DomainInfo { get; set; } = new(false, null);
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    /// <summary>Raised when the whole state (status, details, profile list) has been refreshed.</summary>
    public event EventHandler? Reloaded;

    public bool HasUser => _service.Current is not null;
    public bool CanUseWindowsAccount => DomainInfo.IsJoined && !IsBusy;

    // new local profile form
    [ObservableProperty] public partial string NewName { get; set; } = "";
    [ObservableProperty] public partial string NewNickname { get; set; } = "";
    [ObservableProperty] public partial string NewAvatar { get; set; } = "🙂";
    [ObservableProperty] public partial string NewPin { get; set; } = "";

    // manual domain login form
    [ObservableProperty] public partial string DomainLogin { get; set; } = "";
    /// <summary>Held only until the sign-in attempt ends; never saved.</summary>
    [ObservableProperty] public partial string DomainPassword { get; set; } = "";

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanUseWindowsAccount));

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
        RefreshDomainText();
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

    [RelayCommand]
    private void CreateLocal()
    {
        Run(() =>
        {
            var p = _service.CreateLocalProfile(NewName, NewNickname, NewAvatar, NewPin);
            NewName = NewNickname = NewPin = "";
            Message = L.T("id.signedIn", p.DisplayName);
        });
    }

    [RelayCommand]
    private async Task UseWindowsAccount()
    {
        await RunAsync(() => _service.SignInWithCurrentDomainUser());
    }

    [RelayCommand]
    private async Task SignInDomain()
    {
        var login = DomainLogin;
        var password = DomainPassword;
        DomainPassword = ""; // do not keep it around while the directory answers
        await RunAsync(() => _service.SignInWithDomainCredentials(login, password));
        password = "";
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
            Message = L.T("id.signedIn", item.Title);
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

    private void Run(Action action)
    {
        Message = null;
        try { action(); }
        catch (IdentityException ex) { Message = ex.Message; }
    }

    private async Task RunAsync(Func<UserProfile> action)
    {
        Message = null;
        IsBusy = true;
        try
        {
            // directory calls can take seconds (network, Kerberos): keep the UI responsive
            var p = await Task.Run(action);
            Message = L.T("id.signedIn", p.DisplayName);
        }
        catch (IdentityException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }
}
