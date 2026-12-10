using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>
/// Small text helpers shared by the steps that copy releases, issues and pull requests as written records
/// (ports of Neutralize and Iso from the PowerShell app).
/// </summary>
public static class MigrationText
{
    private static readonly Regex Mention = new("@(?=[A-Za-z0-9])", RegexOptions.Compiled);

    /// <summary>The report line used when releases, issues and pull requests are not copied a second time.</summary>
    public const string ExistingRepositoryNote =
        "releases, issues and pull requests were NOT copied again, because the repository already existed on the "
        + "new account (this avoids duplicates)";

    /// <summary>
    /// Puts an invisible zero-width space after every "@" that starts a name, so copied text does not
    /// notify people on the new repository.
    /// </summary>
    public static string Neutralize(string? text)
        => Mention.Replace(text ?? string.Empty, "@\u200B");

    /// <summary>A GitHub time stamp as "2024-05-17 08:30 UTC"; anything that is not a time is returned as it is.</summary>
    public static string Iso(string? stamp)
        => !string.IsNullOrEmpty(stamp)
            && DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when)
                ? when.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC"
                : stamp ?? string.Empty;

    /// <summary>The text of a JSON property, or empty when it is missing, null or not text.</summary>
    public static string Text(JsonElement item, string property)
        => item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;

    /// <summary>The object stored in a JSON property, or null when it is missing or not an object.</summary>
    public static JsonElement? Child(JsonElement item, string property)
        => item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.Object
                ? value
                : null;
}
