using System.Text.Json;

namespace GitDock.Core;

/// <summary>
/// The real <see cref="IMigrationSteps"/>: the tested step classes, bound to the old and the new account. Each
/// runner must already be signed in as its account (<see cref="MigrationCodeStep.CreateGitRunnerAs"/>,
/// <see cref="GhClient.CreateRunnerAs"/>); tokens never appear as arguments.
/// </summary>
public sealed class MigrationSteps : IMigrationSteps
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(60);

    private readonly string _from;
    private readonly string _to;
    private readonly IToolRunner _gitSource;
    private readonly GhClient _source;
    private readonly GhClient _destination;
    private readonly MigrationCodeStep _code;
    private readonly MigrationExtrasStep _extras;
    private readonly MigrationReleasesStep _releases;
    private readonly MigrationIssuesStep _issues;
    private readonly MigrationAccountStep _account;
    private readonly Func<string, string, string> _url;

    /// <param name="url">(owner, name) to the address git uses; tests point it at local folders.</param>
    public MigrationSteps(
        string from, string to,
        IToolRunner gitSource, IToolRunner gitDestination, IToolRunner ghSource, IToolRunner ghDestination,
        Func<string, string, string>? url = null, Action<TimeSpan>? pause = null)
    {
        _from = from;
        _to = to;
        _gitSource = gitSource;
        _source = new GhClient(ghSource);
        _destination = new GhClient(ghDestination);
        _url = url ?? ((owner, name) => $"https://github.com/{owner}/{name}.git");
        _code = new MigrationCodeStep(gitSource, gitDestination, _destination, url);
        _extras = new MigrationExtrasStep(gitSource, gitDestination, _source, _destination);
        _releases = new MigrationReleasesStep(ghSource, ghDestination, pause);
        _issues = new MigrationIssuesStep(_source, _destination, pause);
        _account = new MigrationAccountStep(_source, _destination, pause);
    }

    public string WhoAmI(bool source)
    {
        var client = source ? _source : _destination;
        var json = client.TryApi("GET", "user");
        if (json is null) return "(nobody: the sign-in did not work)";
        try
        {
            using var doc = JsonDocument.Parse(json);
            return MigrationText.Text(doc.RootElement, "login");
        }
        catch (JsonException)
        {
            return "(unknown)";
        }
    }

    public void CheckDownload(MigrationRepo repo, string workFolder)
    {
        var result = _gitSource.Run(workFolder, new[] { "ls-remote", "--heads", _url(_from, repo.Name) }, CheckTimeout);
        if (!result.Succeeded)
            throw new InvalidOperationException($"git cannot read {_from}/{repo.Name} with that sign-in: {result.Text}");
    }

    public MigrationCodeResult CopyCode(MigrationRepo repo, string workFolder, bool overwrite, bool makePrivate)
        => _code.Copy(repo, _from, _to, workFolder, overwrite, makePrivate);

    public IReadOnlyList<string> CopyWiki(MigrationRepo repo, string workFolder) => _extras.CopyWiki(repo, _from, _to, workFolder);

    public IReadOnlyList<string> CopyLabels(MigrationRepo repo) => _extras.CopyLabels(repo, _from, _to);

    public IReadOnlyList<string> CopyReleases(MigrationRepo repo, string workFolder, CancellationToken cancel)
        => _releases.Run(repo, _from, _to, workFolder, cancel);

    public IReadOnlyList<string> CopyIssues(MigrationRepo repo, MigrationIssueOptions options, CancellationToken cancel)
        => _issues.Run(repo, _from, _to, options, cancel);

    public IReadOnlyList<string> CopyVariables(MigrationRepo repo) => _extras.CopyVariables(repo, _from, _to);

    public IReadOnlyList<string> CopyCollaborators(MigrationRepo repo) => _extras.CopyCollaborators(repo, _from, _to);

    public IReadOnlyList<string> CopyPages(MigrationRepo repo) => _extras.CopyPages(repo, _from, _to);

    public IReadOnlyList<string> Archive(MigrationRepo repo) => _extras.Archive(repo, _from, _to);

    public IReadOnlyList<string> CopyAccount(
        MigrationAccountOptions options, IReadOnlySet<string> alreadyCopiedGists, Action<string> gistCopied,
        CancellationToken cancel)
        => _account.Run(_from, _to, options, alreadyCopiedGists, gistCopied, cancel);
}
