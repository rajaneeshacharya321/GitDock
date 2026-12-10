using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>What copying one repository's code did. <see cref="Notes"/> are plain-words report lines.</summary>
/// <param name="Skipped">True when nothing was changed because the new account already has it.</param>
/// <param name="AlreadyExisted">True when the new account owned it before this run.</param>
public sealed record MigrationCodeResult(bool Skipped, bool AlreadyExisted, IReadOnlyList<string> Notes);

/// <summary>
/// First step of copying one repository (MIG-02): create it on the new account, copy code, branches,
/// tags and full history, check the copy, then set the default branch and topics. Ported from
/// Migrate-One of the PowerShell app. This CHANGES the new account; the old one is only read.
/// </summary>
public sealed class MigrationCodeStep
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(20);
    private static readonly Regex RepoName = new("^[A-Za-z0-9._-]+$", RegexOptions.Compiled);

    private readonly IToolRunner _gitSource;
    private readonly IToolRunner _gitDestination;
    private readonly GhClient _destination;
    private readonly Func<string, string, string> _url;

    /// <param name="gitSource">git signed in as the old account (see <see cref="CreateGitRunnerAs"/>).</param>
    /// <param name="gitDestination">git signed in as the new account.</param>
    /// <param name="destination">gh signed in as the new account.</param>
    /// <param name="url">(owner, name) to the address git uses; tests point it at local folders.</param>
    public MigrationCodeStep(
        IToolRunner gitSource, IToolRunner gitDestination, GhClient destination,
        Func<string, string, string>? url = null)
    {
        _gitSource = gitSource;
        _gitDestination = gitDestination;
        _destination = destination;
        _url = url ?? ((owner, name) => $"https://github.com/{owner}/{name}.git");
    }

    /// <summary>
    /// A git runner that signs in with <paramref name="token"/>. The token travels in git's
    /// environment-variable settings, never as an argument, and no credential helper may ask anything.
    /// </summary>
    public static GitRunner CreateGitRunnerAs(string token, string gitExe = "git")
        => new(gitExe, new Dictionary<string, string>
        {
            ["GCM_INTERACTIVE"] = "never",
            ["GIT_CONFIG_COUNT"] = "2",
            ["GIT_CONFIG_KEY_0"] = "credential.helper",
            ["GIT_CONFIG_VALUE_0"] = string.Empty,
            ["GIT_CONFIG_KEY_1"] = "http.https://github.com/.extraHeader",
            ["GIT_CONFIG_VALUE_1"] = "Authorization: Basic "
                + Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token)),
        });

    /// <param name="workFolder">An empty temporary folder; the caller deletes it afterwards.</param>
    /// <param name="overwrite">When the new account already has it: true = force the old content over it.</param>
    public MigrationCodeResult Copy(
        MigrationRepo repo, string from, string to, string workFolder, bool overwrite, bool makePrivate)
    {
        if (!ClubClient.IsValidLogin(from)) throw new ArgumentException($"\"{from}\" is not a GitHub user name.", nameof(from));
        if (!ClubClient.IsValidLogin(to)) throw new ArgumentException($"\"{to}\" is not a GitHub user name.", nameof(to));
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Pick two different accounts.", nameof(to));
        var name = repo.Name;
        if (!RepoName.IsMatch(name) || name is "." or "..")
            throw new ArgumentException($"\"{name}\" is not a repository name.", nameof(repo));

        var full = $"{to}/{name}";
        var notes = new List<string>();
        var exists = Exists(full);
        if (exists && !overwrite)
        {
            notes.Add($"skipped: it already exists on the new account: https://github.com/{full}");
            return new MigrationCodeResult(true, true, notes);
        }

        // Download first: if that fails, nothing has been created on the new account.
        var mirror = Path.Combine(workFolder, name + ".git");
        Must(_gitSource.Run(workFolder, new[] { "clone", "--mirror", _url(from, name), mirror }, GitTimeout),
            "Downloading the repository");
        var refs = _gitSource.Run(mirror, new[] { "for-each-ref", "--format=%(objectname) %(refname)", "refs/heads", "refs/tags" });
        Must(refs, "Reading the branches and tags");
        var source = ReadRefs(refs.Output);

        if (!exists) Create(repo, full, makePrivate);
        Upload(source, mirror, _url(to, name), exists, notes);

        if (repo.DefaultBranch is { Length: > 0 } branch && source.ContainsKey("refs/heads/" + branch))
            TrySet("PATCH", $"repos/{full}", new { default_branch = branch }, "could not set the default branch", notes);
        if (repo.Topics.Count > 0)
            TrySet("PUT", $"repos/{full}/topics", new { names = repo.Topics }, "topics not copied", notes);
        if (Directory.Exists(Path.Combine(mirror, "lfs")))
            notes.Add("NOTE: this repository uses Git LFS; large LFS files are not included. "
                + "Copy them with: git lfs fetch --all / git lfs push --all");

        return new MigrationCodeResult(false, exists, notes);
    }

    /// <summary>Only a repository truly owned by the new account counts (a redirect does not).</summary>
    private bool Exists(string full)
    {
        var answer = _destination.TryApi("GET", "repos/" + full);
        if (string.IsNullOrWhiteSpace(answer)) return false;
        using var doc = JsonDocument.Parse(answer);
        return doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty("full_name", out var n)
            && string.Equals(n.GetString(), full, StringComparison.OrdinalIgnoreCase);
    }

    private void Create(MigrationRepo repo, string full, bool makePrivate)
    {
        _destination.Api("POST", "user/repos", JsonSerializer.Serialize(new
        {
            name = repo.Name,
            @private = repo.IsPrivate || makePrivate,
            description = repo.Description ?? string.Empty,
            homepage = repo.Homepage ?? string.Empty,
            has_issues = repo.HasIssues,
            has_wiki = repo.HasWiki,
        }));
        if (!Exists(full))
            throw new InvalidOperationException(
                $"The new repository was created but cannot be found at https://github.com/{full}.");
    }

    private void Upload(
        IReadOnlyDictionary<string, string> source, string mirror, string url, bool force, List<string> notes)
    {
        if (source.Count == 0)
        {
            notes.Add("code: the repository is empty");
            return;
        }

        var branches = source.Keys.Count(k => k.StartsWith("refs/heads/", StringComparison.Ordinal));
        var tags = source.Count - branches;
        Must(Push("--all"), "Uploading the branches");
        if (tags > 0)
        {
            var pushed = Push("--tags");
            if (!pushed.Succeeded) notes.Add("WARNING: tags were not all uploaded: " + pushed.Text);
        }

        var listed = _gitDestination.Run(mirror, new[] { "ls-remote", "--heads", "--tags", url }, GitTimeout);
        Must(listed, "Checking the copy");
        var copy = ReadRefs(listed.Output);
        var bad = source.Where(s => !copy.TryGetValue(s.Key, out var sha) || sha != s.Value)
            .Select(s => s.Key).ToList();
        notes.Add(bad.Count == 0
            ? $"code: {branches} branch(es), {tags} tag(s), full history - verified identical"
            : $"WARNING: {bad.Count} branch/tag(s) differ after upload: {string.Join(", ", bad.Take(5))}");

        GitResult Push(string what)
        {
            var args = new List<string> { "push", what };
            if (force) args.Add("--force");
            args.Add(url);
            return _gitDestination.Run(mirror, args, GitTimeout);
        }
    }

    /// <summary>"sha ref" lines (for-each-ref and ls-remote) to ref -> sha; peeled tags are ignored.</summary>
    private static Dictionary<string, string> ReadRefs(string output)
        => output.Split('\n')
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length == 2 && !p[1].EndsWith("^{}", StringComparison.Ordinal))
            .ToDictionary(p => p[1], p => p[0], StringComparer.Ordinal);

    private void TrySet(string method, string endpoint, object body, string failure, List<string> notes)
    {
        try { _destination.Api(method, endpoint, JsonSerializer.Serialize(body)); }
        catch (GitException ex) { notes.Add($"note: {failure}: {ex.Message}"); }
    }

    private static void Must(GitResult result, string what)
    {
        if (!result.Succeeded) throw new GitException(what, result);
    }
}
