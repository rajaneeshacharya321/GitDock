using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>
/// The checks made on collected changes before they are saved and sent (Check-Staged in the PowerShell
/// app): files GitHub would refuse because of their size, and files that look like secrets.
/// </summary>
public static class SendChecks
{
    /// <summary>GitHub refuses files over 100 MB; stay a little under it.</summary>
    public const long MaxFileBytes = 95L * 1024 * 1024;

    private static readonly Regex Risky = new(
        @"(^|/)(\.env(\..+)?|id_rsa|id_ed25519|[^/]+\.pem|[^/]+\.pfx|[^/]+\.p12)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>True for names like .env, .env.local, id_rsa, id_ed25519, *.pem, *.pfx, *.p12 (any folder).</summary>
    public static bool LooksSecret(string path) => Risky.IsMatch(path.Replace('\\', '/'));

    /// <summary>The paths that look like secrets, in the given order.</summary>
    public static IReadOnlyList<string> Secrets(IEnumerable<string> paths) => paths.Where(LooksSecret).ToList();

    /// <summary>The paths (relative to <paramref name="directory"/>) of existing files over <see cref="MaxFileBytes"/>.</summary>
    public static IReadOnlyList<string> TooBig(string directory, IEnumerable<string> paths)
        => paths.Where(p =>
        {
            var full = Path.Combine(directory, p);
            return File.Exists(full) && new FileInfo(full).Length > MaxFileBytes;
        }).ToList();
}
