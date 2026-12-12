using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>The parts of the repository settings page, in the order of the drop-down.</summary>
public enum ConfigSection
{
    Secrets,
    Variables,
    Collaborators,
    Website,
    Branches,
    Webhooks,
    DeployKeys,
}

/// <summary>One entry. <paramref name="Key"/> is what a delete needs: name, user, branch or id (empty: nothing to delete).</summary>
public sealed record ConfigRow(string Key, string Name, string Detail, string Url = "");

public sealed record ConfigList(bool Ok, string Message, IReadOnlyList<ConfigRow> Rows);

/// <summary>
/// Secrets, variables, collaborators, website, branch protection, webhooks and deploy keys of one repository
/// (SET-01..05; ps:2437-2474, 3382-3454). Writes change real GitHub state. Secret values are never put in
/// arguments or messages. Tests use a fake <see cref="IToolRunner"/>.
/// </summary>
public sealed class RepoConfig(IToolRunner gh)
{
    public static readonly IReadOnlyList<string> SectionTexts =
        ["Secrets", "Variables", "Collaborators", "Website (Pages)", "Branch protection", "Webhooks", "Deploy keys"];

    /// <summary>The permissions as people read them, weakest first.</summary>
    public static readonly IReadOnlyList<string> Permissions = ["read", "triage", "write", "maintain", "admin"];

    public static readonly IReadOnlyList<string> SiteFolders = ["/", "/docs"];

    public static string Explain(ConfigSection section) => section switch
    {
        ConfigSection.Secrets => "Secrets are write-only: GitHub never shows their values. Workflows read them as secrets.NAME.",
        ConfigSection.Variables => "Variables hold settings that are not secret. Workflows read them as vars.NAME.",
        ConfigSection.Collaborators => "People with direct access to this repository. Invitations go out by e-mail.",
        ConfigSection.Website => "GitHub Pages publishes the files of a branch as a free website (public repositories on free accounts).",
        ConfigSection.Branches => "Protecting a branch blocks force-push and deletion, and lets changes in only through pull requests (private repositories need a paid plan).",
        ConfigSection.Webhooks => "Webhooks tell other services when something happens in this repository.",
        _ => "Deploy keys give a server access to just this repository.",
    };

    public static bool IsValidName(string? name) => name is not null && Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]{0,99}\z");

    public static bool IsValidUser(string? user) => user is not null && Regex.IsMatch(user, @"^[A-Za-z0-9][A-Za-z0-9-]{0,38}\z");

    // ---- reading ----

    public ConfigList List(string repo, ConfigSection section)
    {
        if (!RepoManage.IsValidFullName(repo)) return new(false, "That repository name is not valid.", []);
        var r = section switch
        {
            ConfigSection.Secrets => Run(["secret", "list", "-R", repo, "--json", "name,updatedAt"]),
            ConfigSection.Variables => Run(["variable", "list", "-R", repo, "--json", "name,value,updatedAt"]),
            ConfigSection.Collaborators => Pages($"repos/{repo}/collaborators?per_page=100"),
            ConfigSection.Website => Run(["api", $"repos/{repo}/pages"]),
            ConfigSection.Branches => Pages($"repos/{repo}/branches?per_page=100"),
            ConfigSection.Webhooks => Pages($"repos/{repo}/hooks?per_page=100"),
            _ => Pages($"repos/{repo}/keys?per_page=100"),
        };
        if (!r.Succeeded)
        {
            // GitHub answers "not found" when there is simply no website yet.
            if (section == ConfigSection.Website && (r.Text.Contains("404") || r.Text.Contains("Not Found", StringComparison.OrdinalIgnoreCase)))
                return new(true, "The website is not switched on.", [new ConfigRow("", "(website is not switched on)", "")]);
            return new(false, "Could not read the list: " + r.Text, []);
        }
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var rows = section == ConfigSection.Website
                ? [ReadSite(doc.RootElement)]
                : Items(doc.RootElement).Select(e => ReadRow(section, e)).ToList();
            return new(true, $"{repo}: {rows.Count} {(rows.Count == 1 ? "entry" : "entries")}.", rows);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", []);
        }
    }

    // ---- writing ----

    public RepoManageResult SetSecret(string repo, string name, string value)
    {
        name = name.Trim();
        if (!RepoManage.IsValidFullName(repo)) return Fail("That repository name is not valid.");
        if (!IsValidName(name)) return Fail("The name may only contain letters, digits and underscores (e.g. API_KEY).");
        if (value.Length == 0) return Fail("Type the secret value first.");
        if (value.EndsWith('\\')) return Fail("A value ending in a backslash cannot be sent this way. Add it on the GitHub page instead.");
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, EnvLine(name, value), new System.Text.UTF8Encoding(false));
            var r = Run(["secret", "set", "--env-file", file, "-R", repo]);
            return r.Succeeded ? Done($"Secret {name} saved.") : Fail($"Could not save the secret {name}: " + r.Text);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>One line of a .env file that reads back as exactly <paramref name="value"/> (line ends become \n).</summary>
    public static string EnvLine(string name, string value)
        => name + "=\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "\\$")
            .Replace("\r\n", "\n").Replace("\n", "\\n") + "\"";

    public RepoManageResult SetVariable(string repo, string name, string value)
    {
        name = name.Trim();
        if (!RepoManage.IsValidFullName(repo)) return Fail("That repository name is not valid.");
        if (!IsValidName(name)) return Fail("The name may only contain letters, digits and underscores.");
        var r = Run(["variable", "set", name, "--body", value, "-R", repo]);
        return r.Succeeded ? Done($"Variable {name} saved.") : Fail($"Could not save the variable {name}: " + r.Text);
    }

    public RepoManageResult Invite(string repo, string user, string permission)
    {
        user = user.Trim();
        if (!RepoManage.IsValidFullName(repo)) return Fail("That repository name is not valid.");
        if (!IsValidUser(user)) return Fail("Type a GitHub user name.");
        var perm = permission switch { "read" => "pull", "write" => "push", "triage" or "maintain" or "admin" => permission, _ => "" };
        if (perm.Length == 0) return Fail("Pick a permission.");
        var r = Run(["api", "--method", "PUT", $"repos/{repo}/collaborators/{user}", "-f", "permission=" + perm]);
        return r.Succeeded ? Done($"Invitation sent to {user}.") : Fail($"Could not invite {user}: " + r.Text);
    }

    public RepoManageResult EnableSite(string repo, string branch, string folder)
    {
        branch = branch.Trim();
        if (!RepoManage.IsValidFullName(repo)) return Fail("That repository name is not valid.");
        if (!RepoSettings.IsValidBranch(branch)) return Fail("That is not a valid branch name.");
        if (!SiteFolders.Contains(folder)) return Fail("Pick the folder.");
        var json = JsonSerializer.Serialize(new { source = new { branch, path = folder } });
        var r = Send("POST", $"repos/{repo}/pages", json);
        if (!r.Succeeded) r = Send("PUT", $"repos/{repo}/pages", json); // already on: change where it reads from
        return r.Succeeded
            ? Done("Website switched on. It can take a minute or two to appear.")
            : Fail("Could not switch the website on: " + r.Text);
    }

    public RepoManageResult ProtectBranch(string repo, string branch)
    {
        if (!RepoManage.IsValidFullName(repo)) return Fail("That repository name is not valid.");
        if (!RepoSettings.IsValidBranch(branch)) return Fail("Pick a branch in the list first.");
        const string json = """{"required_status_checks":null,"enforce_admins":false,"required_pull_request_reviews":{"required_approving_review_count":0},"restrictions":null,"allow_force_pushes":false,"allow_deletions":false}""";
        var r = Send("PUT", $"repos/{repo}/branches/{Uri.EscapeDataString(branch)}/protection", json);
        return r.Succeeded ? Done($"Branch {branch} is protected.") : Fail($"Could not protect {branch}: " + r.Text);
    }

    public RepoManageResult AddWebhook(string repo, string url, string events)
    {
        url = url.Trim();
        if (!RepoManage.IsValidFullName(repo)) return Fail("That repository name is not valid.");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host.Length == 0)
            return Fail("Type the full address, starting with https://");
        var list = Regex.Split(events, @"[,\s]+").Where(e => e.Length > 0).ToArray();
        if (list.Length == 0) return Fail("Type at least one event, such as push.");
        var r = Send("POST", $"repos/{repo}/hooks", JsonSerializer.Serialize(new
        {
            name = "web",
            active = true,
            events = list,
            config = new { url, content_type = "json" },
        }));
        return r.Succeeded ? Done("Webhook created.") : Fail("Could not create the webhook: " + r.Text);
    }

    public RepoManageResult AddDeployKey(string repo, string title, string key, bool readOnly)
    {
        key = key.Trim();
        if (!RepoManage.IsValidFullName(repo)) return Fail("That repository name is not valid.");
        if (title.Trim().Length == 0) return Fail("Type a title first.");
        if (key.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
            return Fail("That is a private key. Never share it - paste the public key (the .pub file).");
        if (!key.StartsWith("ssh-", StringComparison.Ordinal) && !key.StartsWith("ecdsa-", StringComparison.Ordinal)
            && !key.StartsWith("sk-", StringComparison.Ordinal))
            return Fail("Paste the public key. It starts with ssh- or ecdsa-.");
        var r = Send("POST", $"repos/{repo}/keys", JsonSerializer.Serialize(new { title = title.Trim(), key, read_only = readOnly }));
        return r.Succeeded ? Done("Deploy key added.") : Fail("Could not add the key: " + r.Text);
    }

    /// <summary>Deletes, removes or switches off the entry, depending on the section.</summary>
    public RepoManageResult Delete(string repo, ConfigSection section, string key)
    {
        if (!RepoManage.IsValidFullName(repo)) return Fail("That repository name is not valid.");
        var ok = section switch
        {
            ConfigSection.Secrets or ConfigSection.Variables => IsValidName(key),
            ConfigSection.Collaborators => IsValidUser(key),
            ConfigSection.Website => true,
            ConfigSection.Branches => RepoSettings.IsValidBranch(key),
            _ => key.Length > 0 && key.All(char.IsAsciiDigit),
        };
        if (!ok) return Fail("Pick an entry in the list first.");
        var r = section switch
        {
            ConfigSection.Secrets => Run(["secret", "delete", key, "-R", repo]),
            ConfigSection.Variables => Run(["variable", "delete", key, "-R", repo]),
            ConfigSection.Collaborators => Remove($"repos/{repo}/collaborators/{key}"),
            ConfigSection.Website => Remove($"repos/{repo}/pages"),
            ConfigSection.Branches => Remove($"repos/{repo}/branches/{Uri.EscapeDataString(key)}/protection"),
            ConfigSection.Webhooks => Remove($"repos/{repo}/hooks/{key}"),
            _ => Remove($"repos/{repo}/keys/{key}"),
        };
        var done = section switch
        {
            ConfigSection.Secrets => $"Secret {key} deleted.",
            ConfigSection.Variables => $"Variable {key} deleted.",
            ConfigSection.Collaborators => $"{key} removed from {repo}.",
            ConfigSection.Website => "Website switched off.",
            ConfigSection.Branches => $"Protection removed from {key}.",
            ConfigSection.Webhooks => "Webhook deleted.",
            _ => "Deploy key deleted.",
        };
        return r.Succeeded ? Done(done) : Fail("GitHub refused: " + r.Text);
    }

    // ---- helpers ----

    private GitResult Run(string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private GitResult Pages(string endpoint) => Run(["api", endpoint, "--paginate", "--slurp"]);

    private GitResult Remove(string endpoint) => Run(["api", "--method", "DELETE", endpoint]);

    private GitResult Send(string method, string endpoint, string json)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, json, new System.Text.UTF8Encoding(false));
            return Run(["api", "--method", method, endpoint, "--input", file]);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static RepoManageResult Done(string message) => new(true, message, false);

    private static RepoManageResult Fail(string message) => new(false, message, false);

    /// <summary>The entries of one array, or of one array per page (<c>--slurp</c>).</summary>
    private static IEnumerable<JsonElement> Items(JsonElement root)
        => root.EnumerateArray().SelectMany(e => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().ToArray() : [e]);

    private static string Text(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString() ?? "",
                JsonValueKind.Number => v.GetRawText(),
                _ => "",
            }
            : "";

    private static bool Flag(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string Day(string date) => date.Length >= 10 ? date[..10] : date;

    private static ConfigRow ReadSite(JsonElement e)
    {
        var source = e.TryGetProperty("source", out var s) ? s : default;
        var url = Text(e, "html_url");
        return new("site", url.Length > 0 ? url : "(website)",
            $"branch {Text(source, "branch")}, folder {Text(source, "path")} {Text(e, "status")}".TrimEnd(), url);
    }

    private static ConfigRow ReadRow(ConfigSection section, JsonElement e)
    {
        switch (section)
        {
            case ConfigSection.Secrets:
                return new(Text(e, "name"), Text(e, "name"), "value hidden, changed " + Day(Text(e, "updatedAt")));
            case ConfigSection.Variables:
                return new(Text(e, "name"), Text(e, "name"), Text(e, "value"));
            case ConfigSection.Collaborators:
                return new(Text(e, "login"), Text(e, "login"), Text(e, "role_name"));
            case ConfigSection.Branches:
                return new(Text(e, "name"), Text(e, "name"), Flag(e, "protected") ? "PROTECTED" : "not protected");
            case ConfigSection.Webhooks:
                var url = e.TryGetProperty("config", out var c) ? Text(c, "url") : "";
                var events = e.TryGetProperty("events", out var list) && list.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", list.EnumerateArray().Select(x => x.GetString()))
                    : "";
                return new(Text(e, "id"), url, $"{(Flag(e, "active") ? "active" : "off")}, events: {events}");
            default:
                return new(Text(e, "id"), Text(e, "title"),
                    $"{(Flag(e, "read_only") ? "read-only" : "read + write")}, added {Day(Text(e, "created_at"))}");
        }
    }
}
