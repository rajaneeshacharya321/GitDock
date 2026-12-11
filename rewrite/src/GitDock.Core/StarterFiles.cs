using System.Text;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>
/// Starter README.md and MIT LICENSE for a project that has none (Ensure-Starter in the PowerShell app, ps:2074).
/// A file counts as "already there" when its name matches case-insensitively: README, README.md, README.txt,
/// or anything starting with LICENSE. Existing files are never touched.
/// </summary>
public static class StarterFiles
{
    private static readonly Regex ReadmeName = new(@"^readme(\.md|\.txt)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex LicenseName = new(@"^license",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The project name to put in the README: the part after the last "/" of "owner/repo", else the plain name.</summary>
    public static string ProjectName(string? repoFullName, string? fallbackName)
    {
        var last = (repoFullName ?? "").Split('/').LastOrDefault() ?? "";
        return string.IsNullOrWhiteSpace(last) ? (fallbackName ?? "") : last;
    }

    public static string Readme(string name, string login, int year)
        => $"# {name}\n\nA short description of what this project does.\n\n## License\n\nMIT (c) {year} {login}\n";

    public static string MitLicense(string login, int year)
        => "MIT License\n\n"
         + $"Copyright (c) {year} {login}\n\n"
         + "Permission is hereby granted, free of charge, to any person obtaining a copy of this software and "
         + "associated documentation files (the \"Software\"), to deal in the Software without restriction, including "
         + "without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell "
         + "copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the "
         + "following conditions:\n\n"
         + "The above copyright notice and this permission notice shall be included in all copies or substantial "
         + "portions of the Software.\n\n"
         + "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT "
         + "LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO "
         + "EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER "
         + "IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR "
         + "THE USE OR OTHER DEALINGS IN THE SOFTWARE.\n";

    /// <summary>
    /// Adds README.md and/or LICENSE to <paramref name="directory"/> when missing (top folder only).
    /// Returns the names it wrote, in that order; empty when nothing was needed.
    /// </summary>
    public static IReadOnlyList<string> Ensure(string directory, string projectName, string login, int? year = null)
    {
        var y = year ?? DateTime.Now.Year;
        var made = new List<string>();
        var names = Directory.EnumerateFiles(directory).Select(Path.GetFileName).OfType<string>().ToList();
        var utf8 = new UTF8Encoding(false);

        if (!names.Any(n => ReadmeName.IsMatch(n)))
        {
            File.WriteAllText(Path.Combine(directory, "README.md"), Readme(projectName, login, y), utf8);
            made.Add("README.md");
        }
        if (!names.Any(n => LicenseName.IsMatch(n)))
        {
            File.WriteAllText(Path.Combine(directory, "LICENSE"), MitLicense(login, y), utf8);
            made.Add("LICENSE");
        }
        return made;
    }

    /// <summary>The log line for the files written, or null when none were.</summary>
    public static string? AddedMessage(IReadOnlyList<string> made)
        => made.Count == 0 ? null : "Starter files added: " + string.Join(", ", made);
}
