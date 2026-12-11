namespace GitDock.Core;

public sealed record InstallResult(bool Ok, string Message);

/// <summary>Installs an APK on a phone connected by USB through adb (ps:2601-2612).</summary>
public sealed class PhoneInstaller
{
    private static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(5);

    private readonly IToolRunner _adb;

    public PhoneInstaller(IToolRunner adb) => _adb = adb;

    /// <summary>adb in the Android SDK or platform-tools folder, else "adb" (found through PATH).</summary>
    public static string FindAdb()
    {
        var file = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = OperatingSystem.IsWindows()
            ? new[] { Path.Combine(local, "Android", "Sdk", "platform-tools", file), Path.Combine(@"C:\platform-tools", file) }
            : new[] { Path.Combine(home, "Android", "Sdk", "platform-tools", file) };
        return candidates.FirstOrDefault(File.Exists) ?? "adb";
    }

    public InstallResult Install(string apk)
    {
        if (!File.Exists(apk)) return new(false, "The APK is no longer there: " + apk);
        var folder = Path.GetDirectoryName(Path.GetFullPath(apk))!;

        var devices = _adb.Run(folder, ["devices"]);
        if (!devices.Succeeded) return new(false, "Could not run adb: " + devices.Text);
        if (!devices.Output.Split('\n').Any(l => l.TrimEnd().EndsWith("\tdevice", StringComparison.Ordinal)))
            return new(false, "No phone found. Enable USB debugging, plug it in and accept the prompt on the phone.");

        var r = _adb.Run(folder, ["install", "-r", apk], InstallTimeout);
        var text = (r.Output + "\n" + r.Error).Trim();
        // Some adb versions report a refused install with exit code 0.
        var ok = r.Succeeded && !text.Contains("Failure [", StringComparison.Ordinal);
        if (text.Contains("UPDATE_INCOMPATIBLE", StringComparison.OrdinalIgnoreCase)
            || text.Contains("signatures do not match", StringComparison.OrdinalIgnoreCase))
        {
            text += "\nThe old app was signed with a different key. Uninstall it once, then install again.";
        }
        return new(ok, text);
    }
}
