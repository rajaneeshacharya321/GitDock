using System.ComponentModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Build;

/// <summary>Commit &amp; Build: the project card, the build card and the Go / Cancel button (BUILD-01, 06, 07, 08).</summary>
public sealed partial class BuildViewModel : PageViewModel
{
    private readonly IShellHost _host;

    /// <summary>The project the form holds; typing is saved back into it.</summary>
    private ProjectSettings? _project;

    public BuildViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
        LoadProject();
    }

    private void LoadProject()
    {
        _project = _host.CurrentProject;
        var p = _project ?? new ProjectSettings();
        Source = p.Source;
        Repo = p.Repo;
        IsPrivate = p.Private;
        Message = p.Message;
        AppName = p.AppName;
        Logo = p.Logo;
        CropLogo = p.Crop;
        BeforeCommand = p.BeforeCommand;
        TypeIndex = p.Type is >= 0 and <= 2 ? p.Type : 0;
        Workflow = p.Workflow;
        Java = p.Java;
        Gradle = p.Gradle;
        GradleTask = p.GradleTask;
        PublishRelease = p.Release;
        Upload = p.Upload;
        Build = p.Build;
        PullFirst = p.Pull;
        OpenWhenDone = p.Open;
        Starter = p.Starter;
        LastApk = Steps = Status = "";
        // A project that was just added has nothing typed yet: fill the form from its files.
        if (_project != null && p.Repo.Length == 0 && (File.Exists(p.Source) || Directory.Exists(p.Source))) ReadSource();
    }

    public override void OnSaving()
    {
        if (_project is not { } p) return;
        if (Source.Trim().Length > 0) p.Source = Source.Trim();
        p.Repo = Repo.Trim();
        p.Private = IsPrivate;
        p.Message = Message;
        p.AppName = AppName.Trim();
        p.Logo = Logo.Trim();
        p.Crop = CropLogo;
        p.BeforeCommand = BeforeCommand.Trim();
        p.Type = TypeIndex;
        p.Workflow = Workflow.Trim();
        p.Java = Java.Trim();
        p.Gradle = Gradle.Trim();
        p.GradleTask = GradleTask.Trim();
        p.Release = PublishRelease;
        p.Upload = Upload;
        p.Build = Build;
        p.Pull = PullFirst;
        p.Open = OpenWhenDone;
        p.Starter = Starter;
    }

    public override string Title => "Commit & Build";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateSigningKeyCommand))]
    private string _source = "";

    [ObservableProperty] private string _repo = "";
    [ObservableProperty] private bool _isPrivate = true;
    [ObservableProperty] private string _message = "";

    /// <summary>Index into the type list; the values match <see cref="BuildType"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkflow))]
    [NotifyPropertyChangedFor(nameof(IsAndroid))]
    private int _typeIndex;

    [ObservableProperty] private string _workflow = AndroidWorkflow.DefaultFileName;
    [ObservableProperty] private bool _publishRelease = true;
    [ObservableProperty] private string _java = "";
    [ObservableProperty] private string _gradle = "";
    [ObservableProperty] private string _gradleTask = "";
    [ObservableProperty] private string _appName = "";
    [ObservableProperty] private string _logo = "";
    [ObservableProperty] private bool _cropLogo;
    [ObservableProperty] private Bitmap? _logoPreview;
    [ObservableProperty] private string _branch = "";
    [ObservableProperty] private string _beforeCommand = "";

    [ObservableProperty] private bool _upload = true;
    [ObservableProperty] private bool _build = true;
    [ObservableProperty] private bool _pullFirst = true;
    [ObservableProperty] private bool _openWhenDone = true;
    [ObservableProperty] private bool _starter = true;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _steps = "";

    /// <summary>The newest APK downloaded by a run on this page; Install APK uses it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallApkCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenApkFolderCommand))]
    private string _lastApk = "";

    public bool HasWorkflow => TypeIndex != (int)BuildType.CommitOnly;
    public bool IsAndroid => TypeIndex == (int)BuildType.AndroidApk;
    public bool IsRunning => _host.CanCancel;
    public bool IsIdle => !_host.CanCancel;
    public Stretch LogoStretch => CropLogo ? Stretch.UniformToFill : Stretch.Uniform;

    partial void OnCropLogoChanged(bool value) => OnPropertyChanged(nameof(LogoStretch));

    /// <summary>A label read for another path would mislead; it comes back with "Read project".</summary>
    partial void OnSourceChanged(string value) => Branch = "";

    partial void OnLogoChanged(string value)
    {
        LogoPreview = null;
        var path = value.Trim();
        if (!File.Exists(path)) return;
        try
        {
            LogoPreview = new Bitmap(path);
        }
        catch (Exception ex)
        {
            _host.AddLog("Can't preview that picture (" + ex.Message + "). " + LogoIcons.UnreadableHint);
        }
    }

    private BuildType Type => (BuildType)TypeIndex;

    private bool CanBrowse() => !_host.IsBusy;

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private async Task PickFolderAsync()
    {
        var path = await _host.Dialogs.PickFolderAsync("Project folder");
        if (path != null) UseSource(path);
    }

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private async Task PickZipAsync()
    {
        var path = await _host.Dialogs.PickFileAsync("Project ZIP", "zip");
        if (path != null) UseSource(path);
    }

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private async Task PickLogoAsync()
    {
        var path = await _host.Dialogs.PickFileAsync("Logo picture", "png", "jpg", "jpeg", "webp");
        if (path != null) Logo = path;
    }

    /// <summary>A newly picked source gets its own repository name, not the previous one.</summary>
    private void UseSource(string path)
    {
        Source = path;
        Repo = "";
        ReadSource();
    }

    /// <summary>Fills the form from the folder or ZIP in the source box.</summary>
    [RelayCommand]
    private void ReadSource()
    {
        SourceInfo? info;
        try
        {
            Branch = BuildSource.BranchLabel(_host.Git, Source);
            info = BuildSource.Inspect(Source, Repo, Type, Workflow, OriginUrl);
        }
        catch (Exception ex)
        {
            _host.AddLog("Could not read the project: " + ex.Message);
            return;
        }
        if (info == null) return;
        Repo = info.Repo;
        TypeIndex = (int)info.Type;
        Workflow = info.Workflow;
    }

    private string? OriginUrl(string folder)
    {
        var result = _host.Git.Run(folder, "remote", "get-url", "origin");
        return result.ExitCode == 0 ? result.Output.Trim() : null;
    }

    private bool CanGo() => !_host.IsBusy && !string.IsNullOrWhiteSpace(Source);

    [RelayCommand(CanExecute = nameof(CanGo))]
    private async Task GoAsync()
    {
        _host.SaveProjects();
        var login = _host.Login ?? "";
        var plan = new BuildPlan(
            Source.Trim(), Repo.Trim(), IsPrivate, Message, Type, Workflow,
            Upload, Build, PullFirst, Starter, OpenWhenDone,
            AppName: IsAndroid ? AppName.Trim() : "", Logo: IsAndroid ? Logo.Trim() : "", CropLogo,
            PreCommand: BeforeCommand.Trim(),
            new AndroidWorkflowOptions(Java, Gradle, GradleTask, Release: PublishRelease),
            login, UserId: 0);

        Steps = "";
        Status = "";
        BuildPipelineResult? result = null;

        await _host.RunCancellableJobAsync("Commit & Build", token =>
        {
            var gh = GhClient.CreateRunner();
            var build = plan.Build && plan.Type != BuildType.CommitOnly;
            if (plan.Upload || build)
            {
                Ui(() => Status = "Checking tools...");
                var ready = BuildPreflight.Check(build,
                    () => ToolVersions.ReadGit(_host.Git),
                    () => ToolVersions.ReadGh(gh),
                    () =>
                    {
                        var account = new GhClient(gh).GetAccount(out var note);
                        return (account, note);
                    },
                    () => gh.Run(AppContext.BaseDirectory, "auth", "setup-git"));
                if (!ready.Ok) return ready.Message;
                plan = plan with { Login = ready.Login, UserId = ready.UserId };
                token.ThrowIfCancellationRequested();
            }

            var pipeline = new BuildPipeline(_host.Git, gh, PreCommand.CreateShell(), new BuildRuns(gh),
                new BuildArtifacts(gh), WorkRoot);
            result = pipeline.Run(plan,
                paths => _host.Dialogs.ConfirmFromBackground("Upload files that look like secrets?",
                    string.Join(Environment.NewLine, paths), "Upload them"),
                new BuildReport(
                    line => Ui(() => _host.AddLog(line)),
                    (step, state) => Ui(() => ShowStep(step, state)),
                    text => Ui(() => Status = text)),
                token);
            return result.Message;
        });

        if (result == null)
        {
            Status = "Stopped. See the log.";
            return;
        }
        Repo = result.Repo;
        if (result.Artifacts?.Apks is [var apk, ..]) LastApk = apk.Path;
        TypeIndex = (int)result.Type;
        Workflow = result.Workflow;
        Branch = BuildSource.BranchLabel(_host.Git, Source);
        _host.SaveProjects();
        if (result.Open is { } open) Show(open);
    }

    [RelayCommand]
    private void Cancel() => _host.CancelJob();

    private bool CanMakeKey() => !_host.IsBusy && !string.IsNullOrWhiteSpace(Source);

    [RelayCommand(CanExecute = nameof(CanMakeKey))]
    private async Task CreateSigningKeyAsync()
    {
        var folder = BuildSource.WorkFolder(Source.Trim(), Repo.Trim(), WorkRoot);
        await _host.RunJobAsync("Create signing key", () =>
        {
            if (!Directory.Exists(folder)) return "The project folder does not exist yet. For a ZIP, run Go once first.";
            return new SigningKey(new GitRunner(SigningKey.FindKeytool())).Create(folder).Message;
        });
    }

    private bool CanInstall() => !_host.IsBusy && LastApk.Length > 0;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallApkAsync()
    {
        var apk = LastApk;
        await _host.RunJobAsync("Install APK",
            () => new PhoneInstaller(new GitRunner(PhoneInstaller.FindAdb())).Install(apk).Message);
    }

    private bool HasApk() => LastApk.Length > 0;

    [RelayCommand(CanExecute = nameof(HasApk))]
    private void OpenApkFolder() => Show(LastApk);

    private static string WorkRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitDock", "work");

    private static void Ui(Action action) => Dispatcher.UIThread.Post(action);

    private void ShowStep(BuildStep step, StepState state)
    {
        var line = $"{(int)step}. {step}: {state}";
        var lines = Steps.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !l.StartsWith($"{(int)step}.", StringComparison.Ordinal))
            .Append(line);
        Steps = string.Join('\n', lines.Order(StringComparer.Ordinal));
    }

    private void Show(string open)
    {
        if (open.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) _host.Launcher.OpenUrl(open);
        else if (Directory.Exists(open)) _host.Launcher.OpenFolder(open);
        else if (Path.GetDirectoryName(open) is { Length: > 0 } folder) _host.Launcher.OpenFolder(folder);
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IShellHost.CurrentProject) && _host.CurrentProject != _project) LoadProject();
        if (e.PropertyName is not (nameof(IShellHost.IsBusy) or nameof(IShellHost.CanCancel))) return;
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsIdle));
        GoCommand.NotifyCanExecuteChanged();
        PickFolderCommand.NotifyCanExecuteChanged();
        PickZipCommand.NotifyCanExecuteChanged();
        PickLogoCommand.NotifyCanExecuteChanged();
        CreateSigningKeyCommand.NotifyCanExecuteChanged();
        InstallApkCommand.NotifyCanExecuteChanged();
    }
}
