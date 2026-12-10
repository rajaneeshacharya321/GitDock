using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>Whether to copy issues and pull requests (the two check boxes of the Migrate page).</summary>
public sealed record MigrationIssueOptions(bool Issues = false, bool PullRequests = false);

/// <summary>
/// Copies the issues and pull requests of one repository as written records (MIG-02), oldest first. Ported
/// from the issues block of Migrate-One in the PowerShell app. GitHub cannot copy a pull request, so it becomes
/// an issue with the label "migrated-pr"; every copy starts with a note saying where it came from. The caller
/// does NOT run this step when the repository already existed (see <see cref="MigrationText.ExistingRepositoryNote"/>).
/// This CHANGES the new account; the old one is only read.
/// </summary>
public sealed class MigrationIssuesStep
{
    /// <summary>The label that marks a copied pull request.</summary>
    public const string PullRequestLabel = "migrated-pr";

    private static readonly Regex RepoName = new("^[A-Za-z0-9._-]+$", RegexOptions.Compiled);

    private readonly GhClient _source;
    private readonly GhClient _destination;
    private readonly Action<TimeSpan> _pause;

    /// <param name="source">gh signed in as the old account (read only).</param>
    /// <param name="destination">gh signed in as the new account.</param>
    /// <param name="pause">Waits between two calls to stay gentle with GitHub; tests pass a no-op.</param>
    public MigrationIssuesStep(GhClient source, GhClient destination, Action<TimeSpan>? pause = null)
    {
        _source = source;
        _destination = destination;
        _pause = pause ?? Thread.Sleep;
    }

    /// <returns>
    /// Plain-words report lines. Like the old app, a refusal from GitHub ends this step with one line that
    /// carries the reason; what was copied up to then stays on the new repository.
    /// </returns>
    public IReadOnlyList<string> Run(
        MigrationRepo repo, string from, string to, MigrationIssueOptions options, CancellationToken cancel = default)
    {
        Check(repo, from, to);
        if (!options.Issues && !options.PullRequests) return Array.Empty<string>();

        var origin = $"{from}/{repo.Name}";
        var target = $"{to}/{repo.Name}";
        try
        {
            var items = _source.ApiList($"repos/{origin}/issues?state=all&per_page=100&sort=created&direction=asc");
            if (options.PullRequests)
            {
                _destination.TryApi("POST", $"repos/{target}/labels", JsonSerializer.Serialize(new
                {
                    name = PullRequestLabel,
                    color = "8957e5",
                    description = "Pull request copied from the old account",
                }));
            }

            var issues = 0;
            var pullRequests = 0;
            foreach (var item in items)
            {
                cancel.ThrowIfCancellationRequested();
                var isPullRequest = item.ValueKind == JsonValueKind.Object
                                    && item.TryGetProperty("pull_request", out var pr)
                                    && pr.ValueKind == JsonValueKind.Object;
                if (isPullRequest ? !options.PullRequests : !options.Issues) continue;

                CopyOne(item, isPullRequest, origin, target, cancel);
                if (isPullRequest) pullRequests++;
                else issues++;
                _pause(TimeSpan.FromSeconds(1));
            }

            return new[] { $"issues: {issues} copied; pull requests (as records): {pullRequests}" };
        }
        catch (Exception ex) when (ex is GitException or JsonException)
        {
            return new[] { "issues / pull requests: " + ex.Message };
        }
    }

    /// <summary>The note at the top of a copy: the old number, who opened it, when, and the old address.</summary>
    public static string Header(JsonElement item, bool isPullRequest, string origin)
    {
        var kind = isPullRequest ? "pull request" : "issue";
        var author = MigrationText.Child(item, "user") is { } user ? MigrationText.Text(user, "login") : string.Empty;
        return $"> Copied from **{origin}#{Number(item, "number")}** ({kind}) - originally opened by @{author} on "
               + $"{MigrationText.Iso(MigrationText.Text(item, "created_at"))}\n> {MigrationText.Text(item, "html_url")}\n\n";
    }

    /// <summary>The text of a copied comment: who wrote it and when, then the old text.</summary>
    public static string CommentText(JsonElement comment)
    {
        var author = MigrationText.Child(comment, "user") is { } user ? MigrationText.Text(user, "login") : string.Empty;
        return MigrationText.Neutralize(
            $"**@{author}** commented on {MigrationText.Iso(MigrationText.Text(comment, "created_at"))}:\n\n"
            + MigrationText.Text(comment, "body"));
    }

    private void CopyOne(JsonElement item, bool isPullRequest, string origin, string target, CancellationToken cancel)
    {
        var number = Number(item, "number");
        var title = MigrationText.Text(item, "title");
        if (isPullRequest) title = $"[PR #{number}] {title}";

        var labels = new List<string>();
        if (item.TryGetProperty("labels", out var old) && old.ValueKind == JsonValueKind.Array)
        {
            foreach (var label in old.EnumerateArray())
            {
                var name = MigrationText.Text(label, "name");
                if (name.Length > 0) labels.Add(name);
            }
        }
        if (isPullRequest) labels.Add(PullRequestLabel);

        var body = MigrationText.Neutralize(Header(item, isPullRequest, origin) + MigrationText.Text(item, "body"));
        var made = _destination.Api("POST", $"repos/{target}/issues",
            JsonSerializer.Serialize(new { title, body, labels }));
        using var answer = JsonDocument.Parse(made);
        var created = Number(answer.RootElement, "number");
        if (created <= 0) throw new JsonException($"GitHub did not say which number the copy of #{number} got");

        if (Number(item, "comments") > 0)
        {
            foreach (var comment in _source.ApiList($"repos/{origin}/issues/{number}/comments?per_page=100"))
            {
                cancel.ThrowIfCancellationRequested();
                _destination.Api("POST", $"repos/{target}/issues/{created}/comments",
                    JsonSerializer.Serialize(new { body = CommentText(comment) }));
                _pause(TimeSpan.FromSeconds(1));
            }
        }

        if (MigrationText.Text(item, "state") == "closed")
            _destination.Api("PATCH", $"repos/{target}/issues/{created}", JsonSerializer.Serialize(new { state = "closed" }));
    }

    private static long Number(JsonElement item, string property)
        => item.ValueKind == JsonValueKind.Object
           && item.TryGetProperty(property, out var value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetInt64(out var number)
            ? number
            : 0;

    private static void Check(MigrationRepo repo, string from, string to)
    {
        if (!ClubClient.IsValidLogin(from)) throw new ArgumentException($"\"{from}\" is not a GitHub user name.", nameof(from));
        if (!ClubClient.IsValidLogin(to)) throw new ArgumentException($"\"{to}\" is not a GitHub user name.", nameof(to));
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Pick two different accounts.", nameof(to));
        if (!RepoName.IsMatch(repo.Name) || repo.Name is "." or "..")
            throw new ArgumentException($"\"{repo.Name}\" is not a repository name.", nameof(repo));
    }
}
