namespace GitDock.Core;

/// <summary>Result of creating the signing key. <paramref name="Created"/> is false when one already existed.</summary>
public sealed record KeyResult(bool Ok, string Message, string Path, bool Created);

/// <summary>
/// The debug signing key of an Android project (ps:2576-2592). The same key on every build lets a new APK
/// install over the old one. The password "android" is the public Android debug-key convention, not a secret.
/// </summary>
public sealed class SigningKey
{
    public const string FileName = "debug.keystore";
    public const string InstallHint =
        "Java's keytool was not found. Install a JDK (for example: winget install EclipseAdoptium.Temurin.17.JDK) or Android Studio, then try again.";

    private readonly IToolRunner _keytool;

    public SigningKey(IToolRunner keytool) => _keytool = keytool;

    /// <summary>keytool from JAVA_HOME, Android Studio or a JDK folder, else "keytool" (found through PATH).</summary>
    public static string FindKeytool()
    {
        var file = OperatingSystem.IsWindows() ? "keytool.exe" : "keytool";
        var found = new List<string>();
        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome)) found.Add(Path.Combine(javaHome, "bin", file));

        if (OperatingSystem.IsWindows())
        {
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            found.Add(Path.Combine(programs, "Android", "Android Studio", "jbr", "bin", file));
            foreach (var vendor in new[] { "Eclipse Adoptium", "Java" })
                found.AddRange(UnderEach(Path.Combine(programs, vendor), file));
            found.AddRange(UnderEach(Path.Combine(programs, "Microsoft"), file, "jdk-"));
        }
        else
        {
            found.AddRange(UnderEach("/usr/lib/jvm", file));
            found.Add("/opt/android-studio/jbr/bin/" + file);
        }
        return found.FirstOrDefault(File.Exists) ?? "keytool";
    }

    private static IEnumerable<string> UnderEach(string parent, string file, string prefix = "")
    {
        if (!Directory.Exists(parent)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(parent).OrderByDescending(d => d, StringComparer.Ordinal))
            if (Path.GetFileName(dir).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                yield return Path.Combine(dir, "bin", file);
    }

    /// <summary>Where the key goes: <c>app/debug.keystore</c> when the project has an app folder, else the top folder.</summary>
    public static string KeyPath(string project)
        => Directory.Exists(Path.Combine(project, "app"))
            ? Path.Combine(project, "app", FileName)
            : Path.Combine(project, FileName);

    /// <summary>Creates the key once; an existing key is kept and reported, never replaced.</summary>
    public KeyResult Create(string project)
    {
        Directory.CreateDirectory(project);
        var key = KeyPath(project);
        if (File.Exists(key)) return new(true, "A signing key already exists: " + key, key, false);

        var r = _keytool.Run(project,
        [
            "-genkeypair", "-v", "-keystore", key, "-storepass", "android", "-alias", "androiddebugkey",
            "-keypass", "android", "-keyalg", "RSA", "-keysize", "2048", "-validity", "10000",
            "-dname", "CN=Android Debug,O=Android,C=US",
        ]);

        if (!r.Succeeded)
        {
            var notStarted = r.ExitCode == -1 && !r.TimedOut && r.Error.StartsWith("Could not start", StringComparison.Ordinal);
            return new(false, notStarted ? InstallHint : "keytool failed: " + r.Text, key, false);
        }
        if (!File.Exists(key)) return new(false, "keytool finished but the key file is missing: " + key, key, false);
        return new(true, "Signing key created: " + key, key, true);
    }
}
