using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GitDock.App.ViewModels;
using GitDock.App.Views;

namespace GitDock.App;

public class App : Application
{
    private GitDock.App.Services.BackupTimer? _backupTimer;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new GitDock.App.Shell.ShellViewModel();
            vm.OpenLast();
            var window = new MainWindow();
            vm.Dialogs = window.Dialogs;
            window.DataContext = vm;
            desktop.MainWindow = window;
            _backupTimer = new GitDock.App.Services.BackupTimer(vm);
            _backupTimer.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
