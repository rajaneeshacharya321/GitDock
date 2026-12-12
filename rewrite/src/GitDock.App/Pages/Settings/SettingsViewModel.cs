using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Settings;

/// <summary>Repository settings: secrets, variables, people, website, protection, webhooks, keys (SET-01..05).</summary>
public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly IShellHost _host;

    /// <summary>What the rows were read from; delete and protect go to these, not to the boxes.</summary>
    private string? _rowsRepo;

    private ConfigSection _rowsSection;

    public SettingsViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
        _repo = host.GitHubRepoFullName ?? "";
    }

    public override string Title => "Repository settings";

    public IReadOnlyList<string> Sections => RepoConfig.SectionTexts;

    public IReadOnlyList<string> Permissions => RepoConfig.Permissions;

    public IReadOnlyList<string> SiteFolders => RepoConfig.SiteFolders;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _repo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Explanation))]
    [NotifyPropertyChangedFor(nameof(IsSecrets))]
    [NotifyPropertyChangedFor(nameof(IsNameValue))]
    [NotifyPropertyChangedFor(nameof(IsVariables))]
    [NotifyPropertyChangedFor(nameof(IsPeople))]
    [NotifyPropertyChangedFor(nameof(IsWebsite))]
    [NotifyPropertyChangedFor(nameof(IsBranches))]
    [NotifyPropertyChangedFor(nameof(IsWebhooks))]
    [NotifyPropertyChangedFor(nameof(IsKeys))]
    [NotifyPropertyChangedFor(nameof(SaveText))]
    [NotifyPropertyChangedFor(nameof(DeleteText))]
    private int _sectionIndex;

    [ObservableProperty] private IReadOnlyList<ConfigRow> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSiteCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private ConfigRow? _selected;

    // Form boxes; which ones show depends on the section.
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _value = "";
    [ObservableProperty] private string _secretValue = "";
    [ObservableProperty] private string _user = "";
    [ObservableProperty] private string _permission = "write";
    [ObservableProperty] private string _siteBranch = "main";
    [ObservableProperty] private string _siteFolder = "/";
    [ObservableProperty] private string _hookUrl = "";
    [ObservableProperty] private string _hookEvents = "push";
    [ObservableProperty] private string _keyTitle = "";
    [ObservableProperty] private string _publicKey = "";
    [ObservableProperty] private bool _keyReadOnly = true;

    private ConfigSection Section => (ConfigSection)Math.Clamp(SectionIndex, 0, RepoConfig.SectionTexts.Count - 1);

    public string Explanation => RepoConfig.Explain(Section);
    public bool IsSecrets => Section == ConfigSection.Secrets;
    public bool IsVariables => Section == ConfigSection.Variables;
    public bool IsNameValue => IsSecrets || IsVariables;
    public bool IsPeople => Section == ConfigSection.Collaborators;
    public bool IsWebsite => Section == ConfigSection.Website;
    public bool IsBranches => Section == ConfigSection.Branches;
    public bool IsWebhooks => Section == ConfigSection.Webhooks;
    public bool IsKeys => Section == ConfigSection.DeployKeys;

    public string SaveText => Section switch
    {
        ConfigSection.Secrets => "Save secret",
        ConfigSection.Variables => "Save variable",
        ConfigSection.Collaborators => "Invite",
        ConfigSection.Website => "Switch website on",
        ConfigSection.Branches => "Protect the picked branch",
        ConfigSection.Webhooks => "Add webhook",
        _ => "Add deploy key",
    };

    public string DeleteText => Section switch
    {
        ConfigSection.Collaborators => "Remove person",
        ConfigSection.Website => "Switch website off",
        ConfigSection.Branches => "Remove protection",
        _ => "Delete",
    };

    private bool CanRead() => !_host.IsBusy && RepoManage.IsValidFullName(Repo.Trim());

    private bool CanDelete() => !_host.IsBusy && _rowsRepo != null && Selected is { Key.Length: > 0 };

    private bool CanSave() => CanRead() && (!IsBranches || CanDelete());

    private bool CanOpenSite() => Selected is { Url.Length: > 0 };

    partial void OnSectionIndexChanged(int value)
    {
        var again = _rowsRepo != null;
        Clear();
        SaveCommand.NotifyCanExecuteChanged();
        if (again && CanRead()) _ = RefreshAsync();
    }

    partial void OnRepoChanged(string value)
    {
        // Rows of another repository must not be acted on.
        if (_rowsRepo != null && _rowsRepo != value.Trim()) Clear();
    }

    partial void OnSelectedChanged(ConfigRow? value)
    {
        if (value == null || value.Key.Length == 0) return;
        if (IsSecrets) Name = value.Key;
        if (IsVariables) (Name, Value) = (value.Key, value.Detail);
    }

    private void Clear()
    {
        Rows = [];
        Selected = null;
        _rowsRepo = null;
        Name = Value = SecretValue = "";
        DeleteCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task RefreshAsync()
    {
        var (repo, section) = (Repo.Trim(), Section);
        ConfigList? list = null;
        await _host.RunJobAsync("Read settings", () =>
        {
            list = new RepoConfig(GhClient.CreateRunner()).List(repo, section);
            return list.Message;
        });
        if (list is not { Ok: true } || section != Section || repo != Repo.Trim()) return;
        _rowsRepo = repo;
        _rowsSection = section;
        Rows = list.Rows;
        Selected = null;
        DeleteCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        var (repo, section) = (Repo.Trim(), Section);
        var (name, value, secret) = (Name, Value, SecretValue);
        var (user, permission) = (User, Permission);
        var (branch, folder) = (SiteBranch, SiteFolder);
        var (url, events) = (HookUrl, HookEvents);
        var (title, key, readOnly) = (KeyTitle, PublicKey, KeyReadOnly);
        var picked = Selected?.Key ?? "";
        var result = await ActAsync(SaveText, c => section switch
        {
            ConfigSection.Secrets => c.SetSecret(repo, name, secret),
            ConfigSection.Variables => c.SetVariable(repo, name, value),
            ConfigSection.Collaborators => c.Invite(repo, user, permission),
            ConfigSection.Website => c.EnableSite(repo, branch, folder),
            ConfigSection.Branches => c.ProtectBranch(repo, picked),
            ConfigSection.Webhooks => c.AddWebhook(repo, url, events),
            _ => c.AddDeployKey(repo, title, key, readOnly),
        });
        if (result is not { Ok: true }) return;
        Name = Value = SecretValue = User = HookUrl = KeyTitle = PublicKey = "";
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (_rowsRepo is not { } repo || Selected is not { Key.Length: > 0 } row) return;
        var section = _rowsSection;
        if (!await _host.Dialogs.ConfirmAsync(DeleteText, $"{DeleteText}: {row.Name}\nin {repo}?", DeleteText)) return;
        if (await ActAsync(DeleteText, c => c.Delete(repo, section, row.Key)) is { Ok: true }) await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanOpenSite))]
    private void OpenSite()
    {
        if (Selected is { Url.Length: > 0 } row) _host.Launcher.OpenUrl(row.Url);
    }

    private async Task<RepoManageResult?> ActAsync(string title, Func<RepoConfig, RepoManageResult> act)
    {
        RepoManageResult? result = null;
        await _host.RunJobAsync(title, () =>
        {
            result = act(new RepoConfig(GhClient.CreateRunner()));
            return result.Message;
        });
        return result;
    }

    public override void OnSessionReset() => Clear();

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IShellHost.GitHubRepoFullName)) Repo = _host.GitHubRepoFullName ?? "";
        if (e.PropertyName != nameof(IShellHost.IsBusy)) return;
        RefreshCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }
}
