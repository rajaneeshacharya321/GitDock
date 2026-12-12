using Avalonia.Controls;
using Avalonia.Platform.Storage;
using GitDock.App.Services;
using GitDock.App.Shell;

namespace GitDock.App.Views;

public partial class MainWindow : Window
{
    /// <summary>The dialogs of this window; the view-model gets the same service.</summary>
    public IDialogService Dialogs { get; }

    public MainWindow()
    {
        Dialogs = new WindowDialogService(this);
        InitializeComponent();
        BrowseButton.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = "Choose a project folder", AllowMultiple = false });
            if (folders.Count > 0 && DataContext is ShellViewModel vm)
                vm.AddProject(folders[0].Path.LocalPath);
        };
        ZipButton.Click += async (_, _) =>
        {
            if (await Dialogs.PickFileAsync("Project ZIP", "zip") is { } zip && DataContext is ShellViewModel vm)
                vm.AddProject(zip);
        };
        RefreshButton.Click += (_, _) => (DataContext as ShellViewModel)?.Refresh();
        Closing += (_, _) => (DataContext as ShellViewModel)?.SaveProjects();
    }
}
