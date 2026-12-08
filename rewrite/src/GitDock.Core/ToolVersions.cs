using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>
/// Finds out whether Git and GitHub CLI are installed and which version (ACC-04, setup card). Both
/// programs print their version with <c>--version</c>; a program that cannot be started counts as "not installed".
/// </summary>
public static class ToolVersions
{
    private static readonly Regex GitVersion = new(@"git version\s+(\d+(?:\.\d+)+)", RegexOptions.Compiled);
    private static readonly Regex GhVersion = new(@"gh version\s+(\d+(?:\.\d+)+)", RegexOptions.Compiled);

    /// <summary>"git version 2.45.0.windows.1" gives "2.45.0"; null when no version is in the text.</summary>
    public static string? ParseGit(string? text) => Match(GitVersion, text);

    /// <summary>"gh version 2.48.1 (date)" gives "2.48.1"; null when no version is in the text.</summary>
    public static string? ParseGh(string? text) => Match(GhVersion, text);

    /// <summary>The installed Git version, or null when Git is missing or does not answer.</summary>
    public static string? ReadGit(IToolRunner git) => Read(git, ParseGit);

    /// <summary>The installed GitHub CLI version, or null when it is missing or does not answer.</summary>
    public static string? ReadGh(IToolRunner gh) => Read(gh, ParseGh);

    private static string? Read(IToolRunner runner, Func<string?, string?> parse)
    {
        var result = runner.Run(Path.GetTempPath(), new[] { "--version" }, TimeSpan.FromSeconds(15));
        return result.Succeeded ? parse(result.Output) : null;
    }

    private static string? Match(Regex pattern, string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var m = pattern.Match(text);
        return m.Success ? m.Groups[1].Value : null;
    }
}
