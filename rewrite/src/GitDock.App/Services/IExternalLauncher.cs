using System.Diagnostics;

namespace GitDock.App.Services;

/// <summary>
/// Things that leave the app: the browser and a visible window for GitHub CLI sign-in. View-models use this
/// seam so they never start processes themselves (roadmap 0.6, "IShell").
/// </summary>
public interface IExternalLauncher
{
    /// <summary>Opens an https address in the default browser. Anything else is refused.</summary>
    void OpenUrl(string url);

    /// <summary>Shows an existing folder in the system's file manager. Anything that is not a folder is refused.</summary>
    void OpenFolder(string folder);

    /// <summary>
    /// Runs <c>gh</c> in its own visible window (sign-in needs a person and a browser) and waits for it to
    /// close. Returns true when gh exited with code 0.
    /// </summary>
    Task<bool> RunGhInWindowAsync(IReadOnlyList<string> args);
}

/// <summary>The real launcher; works on Windows, macOS and Linux through the operating system's shell.</summary>
public sealed class ProcessLauncher : IExternalLauncher
{
    public void OpenUrl(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only https addresses can be opened.", nameof(url));
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    public void OpenFolder(string folder)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("That folder does not exist: " + folder);
        var full = Path.GetFullPath(folder);
        ProcessStartInfo info;
        if (OperatingSystem.IsWindows())
            info = new ProcessStartInfo(full) { UseShellExecute = true };
        else
        {
            info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
            info.ArgumentList.Add(full);
        }
        Process.Start(info)?.Dispose();
    }

    public async Task<bool> RunGhInWindowAsync(IReadOnlyList<string> args)
    {
        var info = new ProcessStartInfo("gh") { UseShellExecute = true, CreateNoWindow = false };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start GitHub CLI.");
        await process.WaitForExitAsync();
        return process.ExitCode == 0;
    }
}

/// <summary>Used until a real launcher is supplied (tests): does nothing, sign-in windows "fail".</summary>
public sealed class NoLauncher : IExternalLauncher
{
    public void OpenUrl(string url) { }
    public void OpenFolder(string folder) { }
    public Task<bool> RunGhInWindowAsync(IReadOnlyList<string> args) => Task.FromResult(false);
}
