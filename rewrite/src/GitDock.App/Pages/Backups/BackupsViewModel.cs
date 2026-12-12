using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Services;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Backups;

/// <summary>Backups of GitHub repositories on this computer, by hand and on a timer (BAK-01/02).</summary>
public sealed partial class BackupsViewModel : PageViewModel
{
    private readonly IShellHost _host;
    private readonly BackupSchedule _schedule = BackupSchedule.Default();
    private readonly RepoBackups _folder = new(new GitRunner(), RepoBackups.DefaultRoot());
    private bool _loading;

    public BackupsViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
        LoadSchedule();
    }

    public override string Title => "Backups";

    /// <summary>Where the backups are kept.</summary>
    public string Folder => _folder.Root;

    public IReadOnlyList<string> HoursTexts { get; } = ["Every hour", "Every 6 hours", "Every 12 hours", "Every 24 hours"];

    [ObservableProperty] private IReadOnlyList<BackupRow> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenBackupCommand))]
    private BackupRow? _selected;

    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _autoOn;
    [ObservableProperty] private int _hoursIndex = 3;
    [ObservableProperty] private string _nextText = "";

    /// <summary>The project's own repository, shown on the "back up this project" button's tip.</summary>
    public string ThisProject => _host.GitHubRepoFullName ?? "";

    private bool CanBackUp() => !_host.IsBusy;
    private bool CanBackUpThis() => !_host.IsBusy && _host.GitHubRepoFullName != null;
    private bool CanOpenBackup() => Selected != null;

    private void LoadSchedule()
    {
        _loading = true;
        var s = _schedule.Load();
        AutoOn = s.Enabled;
        HoursIndex = Math.Max(0, BackupSchedule.HoursChoices.ToList().IndexOf(s.Hours));
        NextText = BackupSchedule.NextText(s);
        _loading = false;
    }

    partial void OnAutoOnChanged(bool value) => SaveSchedule(value ? "Automatic backups switched on." : "Automatic backups switched off.");

    partial void OnHoursIndexChanged(int value) => SaveSchedule(null);

    private void SaveSchedule(string? log)
    {
        if (_loading) return;
        var s = _schedule.Load();
        s.Enabled = AutoOn;
        s.Hours = BackupSchedule.HoursChoices[Math.Clamp(HoursIndex, 0, BackupSchedule.HoursChoices.Count - 1)];
        if (!_schedule.Save(s)) _host.AddLog("Could not save the backup settings.");
        else if (log != null) _host.AddLog(log);
        NextText = BackupSchedule.NextText(s);
    }

    public override async Task OnShownAsync()
    {
        LoadSchedule();
        OnPropertyChanged(nameof(ThisProject));
        BackThisUpCommand.NotifyCanExecuteChanged();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var rows = await Task.Run(_folder.List);
        Rows = rows;
        Selected = null;
        Summary = rows.Count == 0
            ? "No backups yet. Pick a project and click \"Back up this project now\"."
            : $"{rows.Count} backup(s) in {Folder}.";
    }

    /// <summary>The signed-in login; asks GitHub CLI first when it was not checked yet. Null (and a log line) when nobody is signed in.</summary>
    private async Task<string?> LoginAsync()
    {
        if (_host.Login == null) await _host.CheckAccountAsync();
        if (_host.Login != null) return _host.Login;
        _host.AddLog("Please sign in to GitHub first (Accounts page).");
        return null;
    }

    [RelayCommand(CanExecute = nameof(CanBackUpThis))]
    private async Task BackThisUpAsync()
    {
        var full = _host.GitHubRepoFullName;
        if (full == null || await LoginAsync() is not { } login) return;
        var (gh, host) = (_host.Gh, _host);
        await host.RunJobAsync("Back up " + full, () => BackupRunner.BackupOne(gh, login, full));
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanBackUp))]
    private async Task BackAllUpAsync()
    {
        if (await LoginAsync() is not { } login) return;
        var (gh, git, projects) = (_host.Gh, _host.Git, _host.Projects.ToList());
        await _host.RunCancellableJobAsync("Back up all projects",
            ct => BackupRunner.BackupAll(gh, git, login, projects, "manual", ct));
        LoadSchedule();
        await RefreshAsync();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            _host.Launcher.OpenFolder(Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            _host.AddLog("Could not open the backup folder: " + ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenBackup))]
    private void OpenBackup()
    {
        if (Selected is not { } row || !Directory.Exists(row.Path)) return;
        try { _host.Launcher.OpenFolder(row.Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            _host.AddLog("Could not open the folder: " + ex.Message);
        }
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IShellHost.IsBusy) or nameof(IShellHost.GitHubRepoFullName))
        {
            BackThisUpCommand.NotifyCanExecuteChanged();
            BackAllUpCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(ThisProject));
        }
    }
}
