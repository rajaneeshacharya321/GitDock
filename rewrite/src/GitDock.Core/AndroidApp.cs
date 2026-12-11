using System.Text;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>What changing the Android app did. <paramref name="Note"/> is a hint for the log, or null.</summary>
public sealed record AndroidEdit(bool Done, string Message, string? Note = null);

/// <summary>Finds the Android app inside a project and sets its visible name (ps:1160-1198).</summary>
public static class AndroidApp
{
    private static readonly Regex NameEntry = new(
        "<string\\s+name=\"app_name\"[^>]*>.*?</string>", RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly string[] SkippedFolders = ["build", ".gradle", ".git", "node_modules"];

    /// <summary>
    /// The <c>src/main</c> folder of the first module that applies the Android application plugin, or
    /// null. Folders named build, .gradle, .git and node_modules are not searched.
    /// </summary>
    public static string? FindMain(string root)
    {
        if (!Directory.Exists(root)) return null;
        foreach (var manifest in Manifests(root).OrderBy(p => p, StringComparer.Ordinal))
        {
            var main = Path.GetDirectoryName(manifest)!;
            if (!main.Replace('\\', '/').EndsWith("/src/main", StringComparison.Ordinal)) continue;
            var module = Directory.GetParent(Directory.GetParent(main)!.FullName)!.FullName;
            foreach (var gradle in new[] { "build.gradle.kts", "build.gradle" })
            {
                var file = Path.Combine(module, gradle);
                // "android.application" also matches the version-catalog form: alias(libs.plugins.android.application).
                if (File.Exists(file) && File.ReadAllText(file).Contains("android.application", StringComparison.Ordinal))
                    return main;
            }
        }
        return null;
    }

    private static IEnumerable<string> Manifests(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "AndroidManifest.xml"))
            yield return file;
        foreach (var sub in Directory.EnumerateDirectories(folder))
        {
            if (SkippedFolders.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase)) continue;
            foreach (var file in Manifests(sub)) yield return file;
        }
    }

    /// <summary>Escapes a name for an Android string resource (quotes, backslash and XML characters).</summary>
    public static string EscapeResource(string name)
        => name.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\"", "\\\"")
               .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>
    /// Sets <c>app_name</c> in <c>res/values/strings.xml</c> of the Android app in <paramref name="root"/>.
    /// Replaces the old entry, adds one, or creates the file. An empty name does nothing.
    /// </summary>
    public static AndroidEdit SetName(string root, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return new(false, "No app name given.");
        var main = FindMain(root);
        if (main is null) return new(false, "No Android app module found - app name / logo skipped.");

        var entry = "<string name=\"app_name\">" + EscapeResource(name) + "</string>";
        var strings = Path.Combine(main, "res", "values", "strings.xml");
        string text;
        if (File.Exists(strings))
        {
            text = File.ReadAllText(strings);
            if (NameEntry.IsMatch(text)) text = NameEntry.Replace(text, _ => entry);
            else if (text.Contains("</resources>", StringComparison.Ordinal))
                text = text.Replace("</resources>", "    " + entry + "\n</resources>");
            else text = NewFile(entry);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(strings)!);
            text = NewFile(entry);
        }
        File.WriteAllText(strings, text, new UTF8Encoding(false));

        var manifest = File.ReadAllText(Path.Combine(main, "AndroidManifest.xml"));
        var note = manifest.Contains("android:label=\"@string/app_name\"", StringComparison.Ordinal)
            ? null
            : "The manifest does not use @string/app_name as its label, so the visible name may not change.";
        return new(true, "App name set to: " + name, note);
    }

    private static string NewFile(string entry) => "<resources>\n    " + entry + "\n</resources>\n";
}
