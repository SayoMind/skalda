using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.Diagnostics;
using Skalda.Core.Identity;
using Skalda.Core.Localization;

namespace Skalda.ViewModels.Identity;

/// <summary>One read-only line of the "Data from the domain" block.</summary>
public sealed record DirectoryField(string Label, string Value);

/// <summary>
/// The profile editor: avatar (any emoji, an uploaded photo, the directory photo), the contact card and, for a domain
/// user, the data read from Samba AD / Active Directory. There is no Save button: every field is written by the
/// auto-save coordinator shortly after typing stops (and at once when the editor closes).
/// </summary>
public sealed partial class ProfileEditorViewModel : ObservableObject, IDisposable
{
    private readonly IdentityViewModel _owner;
    private readonly IIdentityService _service;
    private readonly IDisposable _saveSource;
    private bool _loading = true;
    private bool _dirty;

    internal ProfileEditorViewModel(IdentityViewModel owner, IIdentityService service, UserProfile profile)
    {
        _owner = owner;
        _service = service;
        ProfileId = profile.Id;
        IsDomain = profile.Kind == ProfileKind.Domain;
        Load(profile);
        _saveSource = owner.Main.AutoSave.Register("profile:" + profile.Id, () => _dirty, Save);
        PropertyChanged += OnFieldChanged;
        _loading = false;
    }

    public string ProfileId { get; }
    public bool IsDomain { get; }
    public MainViewModel Main => _owner.Main;

    // avatar
    [ObservableProperty] public partial string Avatar { get; set; } = "🙂";
    /// <summary>The picture the avatar shows (uploaded or directory photo), or null for the emoji.</summary>
    [ObservableProperty] public partial string? AvatarImage { get; set; }
    [ObservableProperty] public partial bool HasPhoto { get; set; }
    [ObservableProperty] public partial bool HasDirectoryPhoto { get; set; }

    // card
    [ObservableProperty] public partial string FirstName { get; set; } = "";
    [ObservableProperty] public partial string LastName { get; set; } = "";
    [ObservableProperty] public partial string FullName { get; set; } = "";
    [ObservableProperty] public partial string Nickname { get; set; } = "";
    [ObservableProperty] public partial string About { get; set; } = "";
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Department { get; set; } = "";
    [ObservableProperty] public partial string Company { get; set; } = "";
    [ObservableProperty] public partial string Email { get; set; } = "";
    [ObservableProperty] public partial string WorkPhone { get; set; } = "";
    [ObservableProperty] public partial string PersonalPhone { get; set; } = "";
    [ObservableProperty] public partial string Messenger { get; set; } = "";
    [ObservableProperty] public partial string Website { get; set; } = "";

    // what the directory says (shown as placeholders of the fields it fills, and in its own block)
    [ObservableProperty] public partial string DirectoryTitle { get; set; } = "";
    [ObservableProperty] public partial string DirectoryDepartment { get; set; } = "";
    [ObservableProperty] public partial string DirectoryCompany { get; set; } = "";
    [ObservableProperty] public partial string DirectoryEmail { get; set; } = "";
    [ObservableProperty] public partial string DirectoryPhone { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<DirectoryField> DirectoryFields { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<string> Groups { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<string> SystemGroups { get; set; } = [];
    [ObservableProperty] public partial string DirectoryStatus { get; set; } = "";
    [ObservableProperty] public partial bool IsRefreshing { get; set; }

    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsError { get; set; }

    private static readonly HashSet<string> CardFields =
    [
        nameof(FirstName), nameof(LastName), nameof(FullName), nameof(Nickname), nameof(About), nameof(Title), nameof(Department),
        nameof(Company), nameof(Email), nameof(WorkPhone), nameof(PersonalPhone), nameof(Messenger), nameof(Website),
    ];

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName is null || !CardFields.Contains(e.PropertyName)) return;
        _dirty = true;
        Main.AutoSave.MarkDirty();
    }

    private void Load(UserProfile p)
    {
        var was = _loading;
        _loading = true;
        Avatar = p.Avatar;
        AvatarImage = _service.AvatarImagePath(p);
        HasPhoto = p.PhotoHash is not null;
        HasDirectoryPhoto = p.HasDirectoryPhoto;
        FirstName = p.FirstName; LastName = p.LastName; FullName = p.Name; Nickname = p.Nickname; About = p.About;
        Title = p.Title; Department = p.Department; Company = p.Company; Email = p.Email;
        WorkPhone = p.WorkPhone; PersonalPhone = p.PersonalPhone; Messenger = p.Messenger; Website = p.Website;
        var d = p.Directory;
        DirectoryTitle = d?.Title ?? ""; DirectoryDepartment = d?.Department ?? ""; DirectoryCompany = d?.Company ?? "";
        DirectoryEmail = d?.Mail ?? p.UserPrincipalName ?? ""; DirectoryPhone = d?.Phone ?? d?.Mobile ?? "";
        var fields = new List<DirectoryField>();
        void Add(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) fields.Add(new DirectoryField(L.T(key), value!)); }
        if (IsDomain)
        {
            Add("prof.field.fullName", d?.DisplayName ?? p.Name);
            Add("prof.field.login", p.DomainAccount);
            Add("prof.field.upn", p.UserPrincipalName);
            Add("prof.field.title", d?.Title);
            Add("prof.field.department", d?.Department);
            Add("prof.field.company", d?.Company);
            Add("prof.field.mail", d?.Mail);
            Add("prof.field.phone", d?.Phone);
            Add("prof.field.mobile", d?.Mobile);
            Add("prof.field.office", d?.Office);
            Add("prof.field.sid", p.Sid);
        }
        DirectoryFields = fields;
        Groups = p.Groups.ToList();
        SystemGroups = p.SystemGroups.ToList();
        DirectoryStatus = !IsDomain ? "" : d is null ? L.T("prof.dir.never")
            : L.T("prof.dir.refreshed", L.Service.FormatDate(d.RefreshedUtc.LocalDateTime, DateStyle.Medium));
        _loading = was;
    }

    /// <summary>Writes the card (called by the auto-save coordinator, and when the editor closes).</summary>
    private void Save()
    {
        _dirty = false;
        try
        {
            _service.UpdateProfile(ProfileId, p =>
            {
                p.FirstName = FirstName.Trim(); p.LastName = LastName.Trim(); p.Nickname = Nickname.Trim(); p.About = About.Trim();
                p.Title = Title.Trim(); p.Department = Department.Trim(); p.Company = Company.Trim(); p.Email = Email.Trim();
                p.WorkPhone = WorkPhone.Trim(); p.PersonalPhone = PersonalPhone.Trim(); p.Messenger = Messenger.Trim(); p.Website = Website.Trim();
                // the full name follows first + last name when both are typed; a domain name comes from the directory
                var composed = $"{FirstName.Trim()} {LastName.Trim()}".Trim();
                p.Name = !IsDomain && composed.Length > 0 && string.IsNullOrWhiteSpace(FullName) ? composed : FullName.Trim();
            });
            Message = null;
            IsError = false;
        }
        catch (IdentityException ex)
        {
            Message = IdentityViewModel.Describe(ex);
            IsError = true;
        }
    }

    private void ReloadFromService()
    {
        if (_service.Profiles.FirstOrDefault(p => p.Id == ProfileId) is { } p) Load(p);
    }

    [RelayCommand]
    private void SetEmoji(string emoji)
    {
        if (string.IsNullOrWhiteSpace(emoji)) return;
        Run(() =>
        {
            _service.UpdateProfile(ProfileId, p => { p.Avatar = emoji; p.AvatarKind = AvatarKinds.Emoji; p.AvatarChosen = true; });
            Main.RememberEmoji(emoji);
        });
    }

    /// <summary>Stores a photo already cropped by the view (256×256 and 64×64 PNG).</summary>
    public void SetPhoto(byte[] png256, byte[] png64) => Run(() => _service.SetPhoto(ProfileId, png256, png64));

    [RelayCommand] private void UseEmojiAvatar() => Run(() => _service.ResetPhoto(ProfileId, useDirectoryPhoto: false));
    [RelayCommand] private void UseDirectoryPhoto() => Run(() => _service.ResetPhoto(ProfileId, useDirectoryPhoto: true));

    [RelayCommand]
    private async Task RefreshFromDirectory()
    {
        if (!IsDomain) return;
        IsRefreshing = true;
        Message = null;
        try
        {
            var ok = await _owner.RefreshFromDirectoryAsync(ProfileId, quiet: false);
            ReloadFromService();
            Message = ok ? L.T("prof.dir.updated") : _owner.Message;
            IsError = !ok;
        }
        finally { IsRefreshing = false; }
    }

    private void Run(Action action)
    {
        try { action(); ReloadFromService(); Message = null; IsError = false; }
        catch (IdentityException ex) { Message = IdentityViewModel.Describe(ex); IsError = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving the profile picture failed", ex);
            Message = L.T("prof.photoFailed", ex.Message);
            IsError = true;
        }
    }

    /// <summary>Called when the editor closes: writes what is left and stops listening.</summary>
    public void Dispose()
    {
        if (_dirty) Save();
        _saveSource.Dispose();
        PropertyChanged -= OnFieldChanged;
    }
}
