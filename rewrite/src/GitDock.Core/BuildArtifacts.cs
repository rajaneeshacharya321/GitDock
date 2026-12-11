using System.Globalization;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>An APK copied out of a build.</summary>
public sealed record ApkFile(string Path, double SizeMb);

/// <summary>What came out of a finished build.</summary>
/// <param name="Ok">False when an APK was expected and there is none.</param>
/// <param name="Folder">The project's folder under "GitDock Builds".</param>
/// <param name="Show">The first APK or the folder of other files; null when there was nothing to download.</param>
public sealed record ArtifactResult(bool Ok, string Message, string Folder, string? Show, IReadOnlyList<ApkFile> Apks);

/// <summary>
/// Downloads what a build produced and files it under Downloads/GitDock Builds (the download step of
/// ps:1586-1629). Showing the folder is left to the caller.
/// </summary>
public sealed class BuildArtifacts
{
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);
    private static readonly Regex NoArtifacts = new("no valid artifacts|no artifact", RegexOptions.IgnoreCase);

    private readonly IToolRunner _gh;
    private readonly string _outputRoot;
    private readonly Func<DateTime> _now;

    /// <param name="outputRoot">Where builds are kept; tests pass their own.</param>
    /// <param name="now">The local clock used in file names.</param>
    public BuildArtifacts(IToolRunner gh, string? outputRoot = null, Func<DateTime>? now = null)
    {
        _gh = gh;
        _outputRoot = outputRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "GitDock Builds");
        _now = now ?? (() => DateTime.Now);
    }

    /// <param name="repo">"owner/name".</param>
    /// <param name="appName">Used in the APK file name; the repository name when empty.</param>
    /// <param name="requireApk">True for an Android build, where a result without an APK is a failure.</param>
    public ArtifactResult Download(string repo, BuildRun run, string appName, bool requireApk)
    {
        var temp = Directory.CreateTempSubdirectory("gitdock-dl-").FullName;
        try
        {
            var r = _gh.Run(temp,
                ["run", "download", run.Id.ToString(CultureInfo.InvariantCulture), "-R", repo, "-D", temp],
                DownloadTimeout);
            var none = false;
            if (!r.Succeeded)
            {
                if (!NoArtifacts.IsMatch(r.Text)) throw new GitException("Download", r);
                none = true;
            }

            var leaf = repo.Split('/')[^1];
            var folder = Path.Combine(_outputRoot, SafeName(leaf));
            Directory.CreateDirectory(folder);

            if (none)
            {
                return requireApk
                    ? new(false, "The build finished but produced no APK.", folder, null, [])
                    : new(true, "The workflow finished successfully (it produced no downloadable files).", folder, null, []);
            }

            var found = Directory.EnumerateFiles(temp, "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal)
                .ToList();
            if (requireApk && found.Count == 0)
                return new(false, "The build finished but no APK was found in the result.", folder, null, []);

            var stamp = _now().ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture);
            if (found.Count == 0)
            {
                var target = Path.Combine(folder, $"run-{run.Number}_{stamp}");
                CopyAll(temp, target);
                return new(true, "Files from the workflow saved to: " + target, folder, target, []);
            }

            var name = Regex.Replace(appName, @"[^\w\- ]", "").Trim();
            if (name.Length == 0) name = leaf;

            var apks = new List<ApkFile>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var apk in found)
            {
                var stem = name + "_" + stamp;
                if (found.Count > 1) stem += "_" + Path.GetFileNameWithoutExtension(apk);
                // Two modules can both produce "app-debug.apk": number them so neither is lost.
                var file = stem + ".apk";
                for (var i = 2; !used.Add(file); i++) file = $"{stem}_{i}.apk";

                var destination = Path.Combine(folder, file);
                File.Copy(apk, destination, overwrite: true);
                var size = Math.Round(new FileInfo(destination).Length / (1024.0 * 1024.0), 1);
                apks.Add(new ApkFile(destination, size));
            }

            var message = string.Join("\n", apks.Select(a =>
                string.Create(CultureInfo.InvariantCulture, $"APK ready ({a.SizeMb} MB): {a.Path}")));
            return new(true, message, folder, apks[0].Path, apks);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>A name that is safe as a folder name (Safe-Name, ps:768).</summary>
    private static string SafeName(string value)
    {
        var name = Regex.Replace(value, "[^A-Za-z0-9._-]+", "-").Trim('-', '.');
        return name.Length == 0 ? "project" : name;
    }

    private static void CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }
}
