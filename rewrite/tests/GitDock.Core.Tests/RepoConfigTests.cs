using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class RepoConfigTests
{
    private sealed class Fake(string output = "", int code = 0, string error = "") : IToolRunner
    {
        public List<string> Calls { get; } = [];
        public List<string> Files { get; } = [];
        public Func<string, int>? Code { get; set; }

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            var args = arguments.ToList();
            var call = string.Join(' ', args);
            Calls.Add(call);
            foreach (var flag in new[] { "--input", "--env-file" })
            {
                var i = args.IndexOf(flag);
                if (i >= 0) Files.Add(File.ReadAllText(args[i + 1]));
            }
            return new GitResult(Code?.Invoke(call) ?? code, output, error);
        }
    }

    [Fact]
    public void SetSecret_never_puts_the_value_in_the_arguments_and_removes_the_file()
    {
        var gh = new Fake();
        var r = new RepoConfig(gh).SetSecret("me/app", " API_KEY ", "p$a\"s\\s\r\nline2");

        Assert.True(r.Ok);
        Assert.Equal("Secret API_KEY saved.", r.Message);
        Assert.DoesNotContain("line2", gh.Calls.Single());
        Assert.Equal("API_KEY=\"p\\$a\\\"s\\\\s\\nline2\"", gh.Files.Single());
        Assert.False(File.Exists(gh.Calls.Single().Split(' ')[3]));
    }

    [Theory]
    [InlineData("bad name", "v")]
    [InlineData("1X", "v")]
    [InlineData("OK", "")]
    [InlineData("OK", "ends\\")]
    public void SetSecret_refuses_bad_input(string name, string value)
    {
        var gh = new Fake();
        Assert.False(new RepoConfig(gh).SetSecret("me/app", name, value).Ok);
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void SetVariable_and_Invite_build_the_commands()
    {
        var gh = new Fake();
        var config = new RepoConfig(gh);
        Assert.True(config.SetVariable("me/app", "MODE", "fast").Ok);
        Assert.True(config.Invite("me/app", "sam", "write").Ok);
        Assert.True(config.Invite("me/app", "sam", "read").Ok);
        Assert.Equal(new[]
        {
            "variable set MODE --body fast -R me/app",
            "api --method PUT repos/me/app/collaborators/sam -f permission=push",
            "api --method PUT repos/me/app/collaborators/sam -f permission=pull",
        }, gh.Calls);
        Assert.False(config.Invite("me/app", "../x", "write").Ok);
        Assert.False(config.Invite("me/app", "sam", "owner").Ok);
        Assert.Equal(3, gh.Calls.Count);
    }

    [Fact]
    public void EnableSite_changes_an_existing_site()
    {
        var gh = new Fake { Code = c => c.Contains("POST") ? 1 : 0 };
        Assert.True(new RepoConfig(gh).EnableSite("me/app", "main", "/docs").Ok);
        Assert.Equal(2, gh.Calls.Count);
        Assert.Contains("--method PUT repos/me/app/pages", gh.Calls[1]);
        Assert.Equal("""{"source":{"branch":"main","path":"/docs"}}""", gh.Files[1]);
        Assert.False(new RepoConfig(gh).EnableSite("me/app", "main", "/other").Ok);
    }

    [Fact]
    public void ProtectBranch_encodes_the_branch()
    {
        var gh = new Fake();
        Assert.True(new RepoConfig(gh).ProtectBranch("me/app", "task/a").Ok);
        Assert.StartsWith("api --method PUT repos/me/app/branches/task%2Fa/protection --input ", gh.Calls.Single());
        Assert.Contains("\"allow_force_pushes\":false", gh.Files.Single());
    }

    [Fact]
    public void AddWebhook_and_AddDeployKey_check_their_input()
    {
        var gh = new Fake();
        var config = new RepoConfig(gh);
        Assert.False(config.AddWebhook("me/app", "https://", "push").Ok);
        Assert.False(config.AddWebhook("me/app", "ftp://x.example", "push").Ok);
        Assert.False(config.AddWebhook("me/app", "https://x.example", " , ").Ok);
        Assert.False(config.AddDeployKey("me/app", "srv", "-----BEGIN OPENSSH PRIVATE KEY-----", true).Ok);
        Assert.False(config.AddDeployKey("me/app", "srv", "hello", true).Ok);
        Assert.Empty(gh.Calls);
        Assert.True(config.AddWebhook("me/app", "https://x.example/h", "push, release").Ok);
        Assert.True(config.AddDeployKey("me/app", " srv ", "ssh-ed25519 AAAA", true).Ok);
        Assert.Contains("\"events\":[\"push\",\"release\"]", gh.Files[0]);
        Assert.Equal("""{"title":"srv","key":"ssh-ed25519 AAAA","read_only":true}""", gh.Files[1]);
    }

    [Theory]
    [InlineData(ConfigSection.Secrets, "KEY", "secret delete KEY -R me/app")]
    [InlineData(ConfigSection.Variables, "MODE", "variable delete MODE -R me/app")]
    [InlineData(ConfigSection.Collaborators, "sam", "api --method DELETE repos/me/app/collaborators/sam")]
    [InlineData(ConfigSection.Website, "site", "api --method DELETE repos/me/app/pages")]
    [InlineData(ConfigSection.Branches, "main", "api --method DELETE repos/me/app/branches/main/protection")]
    [InlineData(ConfigSection.Webhooks, "12", "api --method DELETE repos/me/app/hooks/12")]
    [InlineData(ConfigSection.DeployKeys, "34", "api --method DELETE repos/me/app/keys/34")]
    public void Delete_uses_the_right_call(ConfigSection section, string key, string expected)
    {
        var gh = new Fake();
        Assert.True(new RepoConfig(gh).Delete("me/app", section, key).Ok);
        Assert.Equal(expected, gh.Calls.Single());
    }

    [Fact]
    public void Delete_refuses_a_key_that_does_not_fit()
    {
        var gh = new Fake();
        Assert.False(new RepoConfig(gh).Delete("me/app", ConfigSection.Webhooks, "1/../2").Ok);
        Assert.False(new RepoConfig(gh).Delete("me/app", ConfigSection.Secrets, "-x").Ok);
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void List_reads_paged_hooks_and_variables()
    {
        var hooks = new Fake("""[[{"id":5,"active":true,"events":["push"],"config":{"url":"https://x.example"}}]]""");
        var list = new RepoConfig(hooks).List("me/app", ConfigSection.Webhooks);
        Assert.Equal(new ConfigRow("5", "https://x.example", "active, events: push"), list.Rows.Single());
        Assert.Equal("api repos/me/app/hooks?per_page=100 --paginate --slurp", hooks.Calls.Single());

        var vars = new Fake("""[{"name":"A","value":"1"},{"name":"B","value":"2"}]""");
        Assert.Equal("me/app: 2 entries.", new RepoConfig(vars).List("me/app", ConfigSection.Variables).Message);
    }

    [Fact]
    public void List_of_a_website_that_is_off_is_not_an_error()
    {
        var off = new RepoConfig(new Fake("", 1, "gh: Not Found (HTTP 404)")).List("me/app", ConfigSection.Website);
        Assert.True(off.Ok);
        Assert.Equal("", off.Rows.Single().Key);
        Assert.False(new RepoConfig(new Fake("", 1, "HTTP 500")).List("me/app", ConfigSection.Website).Ok);

        var on = new RepoConfig(new Fake("""{"html_url":"https://me.github.io/app/","status":"built","source":{"branch":"main","path":"/"}}"""))
            .List("me/app", ConfigSection.Website);
        Assert.Equal("https://me.github.io/app/", on.Rows.Single().Url);
    }
}
