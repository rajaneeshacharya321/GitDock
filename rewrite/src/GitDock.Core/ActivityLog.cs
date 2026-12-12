using System.Text;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>
/// Everything the app did, kept in activity.log in the GitDock data folder (LOG-01, APP-07; ps:662-673).
/// Tokens and passwords are blanked out before a line is written. Logging never throws.
/// </summary>
public sealed class ActivityLog(string file, long maxBytes = 1_048_576, int keepLines = 3000)
{
    private readonly Lock _gate = new();

    /// <summary>The usual place: %LOCALAPPDATA%\GitDock\activity.log.</summary>
    public static ActivityLog Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitDock", "activity.log"));

    public string Folder => Path.GetDirectoryName(Path.GetFullPath(file))!;

    /// <summary>Blanks out GitHub tokens and passwords inside web addresses.</summary>
    public static string Redact(string? text)
    {
        var s = Regex.Replace(text ?? "", @"\b(gh[pousr]_[A-Za-z0-9]{10,}|github_pat_[A-Za-z0-9_]{20,})", "***");
        return Regex.Replace(s, @"(?<=\b[a-z][a-z0-9+.-]*://)[^/\s@]+(?=@)", "***", RegexOptions.IgnoreCase);
    }

    /// <summary>Adds one line with the date and time. Line breaks become spaces.</summary>
    public void Append(string message, DateTime? when = null)
    {
        var line = (when ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            + "  " + Regex.Replace(Redact(message), @"\r?\n", " ") + "\n";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var utf8 = new UTF8Encoding(false);
                File.AppendAllText(file, line, utf8);
                if (new FileInfo(file).Length > maxBytes)
                {
                    var keep = File.ReadAllLines(file).TakeLast(keepLines).ToList();
                    File.WriteAllText(file, string.Concat(keep.Select(l => l + "\n")), utf8);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>The last <paramref name="count"/> lines, newest first. Empty when there is no log.</summary>
    public IReadOnlyList<string> Newest(int count = 500)
    {
        lock (_gate)
        {
            try
            {
                return File.Exists(file) ? File.ReadAllLines(file).TakeLast(count).Reverse().ToList() : [];
            }
            catch (IOException) { return []; }
            catch (UnauthorizedAccessException) { return []; }
        }
    }
}
