using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>
/// Reads the permissions ("token scopes") of GitHub accounts out of the text of
/// <c>gh auth status</c>, and decides which needed ones are missing. Pure text rules, ported from
/// Get-ScopesFor, Missing-Scopes and Club-HasScope of the PowerShell app (and its regression test
/// scopetest.ps1: with two accounts signed in, one account's list must never be shown for the other).
/// </summary>
public static class GhScopes
{
    /// <summary>The everyday permissions GitDock asks for when signing in.</summary>
    public static readonly string[] Everyday = { "repo", "workflow", "gist", "read:org", "delete_repo", "user:follow" };

    /// <summary>The extra permission needed to manage a club (teams and members).</summary>
    public const string TeamScope = "admin:org";

    private static readonly Regex AccountLine =
        new(@"[Ll]og(?:ged)? in to \S+ (?:account|as)\s+(\S+)", RegexOptions.Compiled);

    private static readonly Regex ScopesLine =
        new(@"Token scopes:\s*(.+?)\s*$", RegexOptions.Compiled);

    private static readonly Regex Splitter = new(@"[,\s']+", RegexOptions.Compiled);

    private static readonly Regex ActiveLine =
        new(@"Active account:\s*(true|false)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// <c>gh auth status</c> prints one block per signed-in account ("Logged in to github.com account
    /// NAME" ... "Token scopes: ..."). Returns the scopes text of the block of <paramref name="login"/>.
    /// The old one-account format has a single block: that one is used. When it cannot be told
    /// (several accounts and the login is not among them), returns an empty string, never another
    /// account's list.
    /// </summary>
    public static string For(string? statusText, string? login)
    {
        var current = string.Empty;
        var first = string.Empty;
        // GitHub user names ignore upper/lower case (the PowerShell version did too).
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in (statusText ?? string.Empty).Split('\n'))
        {
            var text = line.TrimEnd('\r');

            var account = AccountLine.Match(text);
            if (account.Success)
            {
                current = account.Groups[1].Value;
                continue;
            }

            var scopes = ScopesLine.Match(text);
            if (scopes.Success)
            {
                if (first.Length == 0) first = scopes.Groups[1].Value;
                if (current.Length > 0 && !found.ContainsKey(current)) found[current] = scopes.Groups[1].Value;
            }
        }

        if (!string.IsNullOrEmpty(login) && found.TryGetValue(login, out var mine)) return mine;
        if (found.Count <= 1 && first.Length > 0) return first;
        return string.Empty;
    }

    /// <summary>The user names of all accounts <c>gh auth status</c> lists, in its order, each once.</summary>
    public static IReadOnlyList<string> Accounts(string? statusText)
        => (statusText ?? string.Empty).Split('\n')
            .Select(line => AccountLine.Match(line.TrimEnd('\r')))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// One row per account in <c>gh auth status</c> (first block wins when a name is listed twice), each with
    /// its own permission list, never another account's. "Active account: true" marks the active one; the old
    /// one-account format has no such line, so a single account counts as active, and with several accounts
    /// and no marker <paramref name="activeLogin"/> (compared ignoring case) decides.
    /// </summary>
    public static IReadOnlyList<GhAccountRow> Overview(string? statusText, string? activeLogin = null)
    {
        var order = new List<string>();
        var scopes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var flagged = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        string? current = null;

        foreach (var line in (statusText ?? string.Empty).Split('\n'))
        {
            var text = line.TrimEnd('\r');

            var account = AccountLine.Match(text);
            if (account.Success)
            {
                var login = account.Groups[1].Value;
                if (scopes.ContainsKey(login)) { current = null; continue; }
                order.Add(login);
                scopes[login] = null;
                current = login;
                continue;
            }

            if (current is null) continue;

            var active = ActiveLine.Match(text);
            if (active.Success)
            {
                flagged[current] = active.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            var found = ScopesLine.Match(text);
            if (found.Success && scopes[current] is null) scopes[current] = found.Groups[1].Value;
        }

        var anyFlagged = flagged.Values.Any(v => v);
        var rows = new List<GhAccountRow>();
        foreach (var login in order)
        {
            var known = scopes[login] is not null;
            var list = scopes[login] ?? string.Empty;
            var isActive = anyFlagged
                ? flagged.TryGetValue(login, out var f) && f
                : order.Count == 1 || (!string.IsNullOrEmpty(activeLogin)
                    && string.Equals(login, activeLogin, StringComparison.OrdinalIgnoreCase));
            rows.Add(new GhAccountRow(login, isActive, list, known, Missing(list), HasTeamScope(list)));
        }
        return rows;
    }

    /// <summary>Splits a scopes text ("'repo', 'gist'" or "repo, gist") into single names.</summary>
    public static IReadOnlyList<string> Split(string? scopesText)
        => Splitter.Split(scopesText ?? string.Empty).Where(x => x.Length > 0).ToList();

    /// <summary>
    /// Which everyday permissions are missing. An unknown (empty) list reports nothing missing, so a
    /// failed read never blocks the person. A wider permission counts for a narrower one
    /// (write:org or admin:org for read:org; user for user:follow).
    /// </summary>
    public static IReadOnlyList<string> Missing(string? scopesText)
    {
        var have = Split(scopesText);
        if (have.Count == 0) return Array.Empty<string>();

        var missing = new List<string>();
        foreach (var need in Everyday)
        {
            var ok = have.Contains(need);
            if (need == "read:org") ok = ok || have.Contains("write:org") || have.Contains("admin:org");
            if (need == "user:follow") ok = ok || have.Contains("user");
            if (!ok) missing.Add(need);
        }
        return missing;
    }

    /// <summary>
    /// True when the team permission (admin:org) is granted. An unknown (empty) list counts as granted,
    /// by design: the check must never stop someone because the read failed.
    /// </summary>
    public static bool HasTeamScope(string? scopesText)
    {
        var have = Split(scopesText);
        return have.Count == 0 || have.Contains(TeamScope);
    }
}
