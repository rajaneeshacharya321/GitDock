using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace GitDock.App.Services;

/// <summary>Dialogs shown as windows owned by the main window.</summary>
public sealed class WindowDialogService : IDialogService
{
    private readonly Window _owner;

    public WindowDialogService(Window owner) => _owner = owner;

    public async Task<bool> ConfirmAsync(string title, string message, string yesText = "Yes")
    {
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        var yes = new Button { Content = yesText, IsDefault = true };
        var no = new Button { Content = "Cancel", IsCancel = true };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { no, yes },
                },
            },
        };
        return await dialog.ShowDialog<bool>(_owner);
    }

    public bool ConfirmFromBackground(string title, string message, string yesText = "Yes")
        => Avalonia.Threading.Dispatcher.UIThread
            .InvokeAsync(() => ConfirmAsync(title, message, yesText))
            .GetAwaiter().GetResult();

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await _owner.StorageProvider.OpenFolderPickerAsync(
            new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].Path.LocalPath : null;
    }

    public async Task<string?> PickFileAsync(string title, params string[] extensions)
    {
        var options = new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = title, AllowMultiple = false };
        if (extensions.Length > 0)
            options.FileTypeFilter = new[]
            {
                new Avalonia.Platform.Storage.FilePickerFileType(string.Join(", ", extensions))
                {
                    Patterns = extensions.Select(e => "*." + e.TrimStart('.')).ToList(),
                },
            };
        var files = await _owner.StorageProvider.OpenFilePickerAsync(options);
        return files.Count > 0 ? files[0].Path.LocalPath : null;
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(string title)
    {
        var files = await _owner.StorageProvider.OpenFilePickerAsync(
            new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = title, AllowMultiple = true });
        return files.Select(f => f.Path.LocalPath).ToList();
    }

    public async Task<bool> CopyTextAsync(string text)
    {
        if (_owner.Clipboard is not { } clipboard) return false;
        await clipboard.SetTextAsync(text);
        return true;
    }

    public void ShowText(string title, string text)
    {
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas, Menlo, monospace"),
        };
        var window = new Window
        {
            Title = title,
            Width = 900,
            Height = 600,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = box,
            },
        };
        window.Show(_owner);
    }
}
