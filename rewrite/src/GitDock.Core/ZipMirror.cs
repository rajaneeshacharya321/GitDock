using System.IO.Compression;

namespace GitDock.Core;

/// <param name="Ok">False when the ZIP could not be read or the copy failed; see <paramref name="Message"/>.</param>
/// <param name="Message">The reason when not Ok; otherwise the last log line.</param>
/// <param name="Lines">What to write to the log, in order (the Write-Log lines of ps:1126-1159).</param>
public sealed record MirrorResult(bool Ok, string Message, IReadOnlyList<string> Lines);

/// <summary>
/// Puts the contents of a ZIP into a project's working folder so the folder ends up exactly like the
/// ZIP (Mirror-Zip, ps:1126-1159). A ZIP that holds one wrapping folder is unwrapped, files the ZIP no
/// longer has are removed, and any ".git" folder is left alone on both sides. An existing debug signing
/// key is always kept, so new APKs keep installing as updates over the old app.
/// The PowerShell app used robocopy /MIR; this is a managed mirror so it also runs on Linux.
/// </summary>
public static class ZipMirror
{
    /// <summary>Single top folders with these names are real project folders and are never unwrapped.</summary>
    private static readonly string[] KeepFolders = ["app", "src", "lib", "docs"];

    /// <summary>The signing keys that survive a mirror, relative to the working folder.</summary>
    public static readonly string[] SigningKeys = ["debug.keystore", Path.Combine("app", "debug.keystore")];

    public static MirrorResult Apply(string zipPath, string destination)
    {
        var lines = new List<string>();
        var extract = Path.Combine(Path.GetTempPath(), "gitdock-extract-" + Guid.NewGuid().ToString("N"));
        try
        {
            lines.Add("Extracting ZIP...");
            try
            {
                Directory.CreateDirectory(extract);
                // ExtractToDirectory refuses entries that would land outside the folder ("zip slip").
                ZipFile.ExtractToDirectory(zipPath, extract, overwriteFiles: true);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                return Fail("Could not read the ZIP: " + e.Message, lines);
            }

            var root = Unwrap(extract);
            Directory.CreateDirectory(destination);

            var kept = new Dictionary<string, byte[]>();
            foreach (var rel in SigningKeys)
            {
                var f = Path.Combine(destination, rel);
                if (File.Exists(f)) kept[rel] = File.ReadAllBytes(f);
            }

            lines.Add("Copying project into the working folder...");
            try
            {
                Mirror(root, destination);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Fail("Copy failed: " + e.Message, lines);
            }

            foreach (var (rel, bytes) in kept)
            {
                var f = Path.Combine(destination, rel);
                if (File.Exists(f) && !File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes))
                    lines.Add($"Keeping your existing signing key ({rel.Replace('\\', '/')}) so updates keep installing over the old app.");
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                File.WriteAllBytes(f, bytes);
            }

            return new MirrorResult(true, lines[^1], lines);
        }
        finally
        {
            TryDelete(extract);
        }
    }

    /// <summary>
    /// Walks down while the folder holds exactly one sub-folder and nothing else (a "__MACOSX" folder
    /// does not count), unless that sub-folder is named app, src, lib or docs.
    /// </summary>
    public static string Unwrap(string folder)
    {
        var root = folder;
        while (true)
        {
            var kids = Directory.EnumerateFileSystemEntries(root)
                .Where(p => !string.Equals(Path.GetFileName(p), "__MACOSX", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (kids.Count == 1 && Directory.Exists(kids[0])
                && !KeepFolders.Contains(Path.GetFileName(kids[0]), StringComparer.OrdinalIgnoreCase))
                root = kids[0];
            else
                return root;
        }
    }

    /// <summary>
    /// Makes <paramref name="destination"/> hold exactly what <paramref name="source"/> holds: copies new
    /// and changed files, removes the rest. Folders named ".git" are skipped on both sides.
    /// </summary>
    public static void Mirror(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var dir in Directory.EnumerateDirectories(destination))
        {
            var name = Path.GetFileName(dir);
            if (IsGit(name)) continue;
            if (!Directory.Exists(Path.Combine(source, name)))
            {
                ClearReadOnly(dir);
                Directory.Delete(dir, recursive: true);
            }
        }
        foreach (var file in Directory.EnumerateFiles(destination))
        {
            if (!File.Exists(Path.Combine(source, Path.GetFileName(file))))
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
        }

        foreach (var file in Directory.EnumerateFiles(source))
        {
            var target = Path.Combine(destination, Path.GetFileName(file));
            if (Directory.Exists(target))
            {
                ClearReadOnly(target);
                Directory.Delete(target, recursive: true);
            }
            if (File.Exists(target) && Same(file, target)) continue;
            if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal);
            File.Copy(file, target, overwrite: true);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file));
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (IsGit(name)) continue;
            var target = Path.Combine(destination, name);
            if (File.Exists(target))
            {
                File.SetAttributes(target, FileAttributes.Normal);
                File.Delete(target);
            }
            Mirror(dir, target);
        }
    }

    private static bool IsGit(string name) => string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase);

    /// <summary>The robocopy test: same size and same last-write time means unchanged.</summary>
    private static bool Same(string a, string b)
    {
        var x = new FileInfo(a);
        var y = new FileInfo(b);
        return x.Length == y.Length && x.LastWriteTimeUtc == y.LastWriteTimeUtc;
    }

    private static void ClearReadOnly(string dir)
    {
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            File.SetAttributes(f, FileAttributes.Normal);
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            ClearReadOnly(dir);
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static MirrorResult Fail(string message, List<string> lines) => new(false, message, lines);
}
