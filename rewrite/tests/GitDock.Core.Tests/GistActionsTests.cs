using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GistActionsTests
{
    private sealed class Fake(string output = "", int code = 0, string error = "") : IToolRunner
    {
        public List<string> Calls { get; } = [];
        public List<string> Bodies { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            var args = arguments.ToList();
            Calls.Add(string.Join(' ', args));
            var i = args.IndexOf("--input");
            if (i >= 0) Bodies.Add(File.ReadAllText(args[i + 1]));
            return new GitResult(code, output, error);
        }
    }

    [Fact]
    public void List_reads_pages_of_gists()
    {
        var gh = new Fake("""
            [[{"id":"abc1","description":"Notes","public":true,"updated_at":"2026-12-01T10:00:00Z","html_url":"https://gist.github.com/abc1","files":{"a.txt":{},"b.txt":{}}}],
             [{"id":"def2","description":null,"public":false,"files":{"run.sh":{}}}]]
            """);

        var list = new GistActions(gh).List();

        Assert.True(list.Ok);
        Assert.Equal("2 gists.", list.Message);
        Assert.Equal("api gists?per_page=100 --paginate --slurp", gh.Calls.Single());
        Assert.Equal("Notes", list.Rows[0].Line);
        Assert.Equal("Public - 2 files - updated 2026-12-01", list.Rows[0].Info);
        Assert.Equal("run.sh", list.Rows[1].Line);
        Assert.Equal("Secret - 1 file", list.Rows[1].Info);
    }

    [Fact]
    public void List_reports_a_failure_or_a_bad_answer()
    {
        var failed = new GistActions(new Fake("", 1, "no gist scope")).List();
        Assert.False(failed.Ok);
        Assert.Contains("no gist scope", failed.Message);
        Assert.False(new GistActions(new Fake("nope")).List().Ok);
    }

    [Fact]
    public void Create_sends_the_file_as_json()
    {
        var gh = new Fake("""{"html_url":"https://gist.github.com/x9"}""");

        var r = new GistActions(gh).Create(" My note ", " notes.txt ", "a\r\nb", false);

        Assert.True(r.Ok);
        Assert.Equal("Gist created: https://gist.github.com/x9", r.Message);
        Assert.StartsWith("api --method POST gists --input ", gh.Calls.Single());
        Assert.Equal("""{"description":"My note","public":false,"files":{"notes.txt":{"content":"a\nb"}}}""", gh.Bodies.Single());
    }

    [Theory]
    [InlineData("", "text")]
    [InlineData("a.txt", "  ")]
    [InlineData("../a.txt", "text")]
    [InlineData("a\\b.txt", "text")]
    [InlineData("-x", "text")]
    [InlineData("..", "text")]
    public void Create_refuses_a_bad_name_or_empty_content(string name, string content)
    {
        var gh = new Fake();
        Assert.False(new GistActions(gh).Create("", name, content, true).Ok);
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void SetDescription_and_Delete_name_the_gist_and_check_the_id()
    {
        var gh = new Fake();
        var actions = new GistActions(gh);
        Assert.True(actions.SetDescription("abc1", " New ").Ok);
        Assert.True(actions.Delete("abc1").Ok);
        Assert.StartsWith("api --method PATCH gists/abc1 --input ", gh.Calls[0]);
        Assert.Equal("""{"description":"New"}""", gh.Bodies.Single());
        Assert.Equal("api --method DELETE gists/abc1", gh.Calls[1]);
        Assert.False(actions.Delete("../x").Ok);
        Assert.False(actions.SetDescription("", "d").Ok);
        Assert.Equal(2, gh.Calls.Count);
    }

    [Fact]
    public void Clone_goes_into_a_new_folder_named_after_the_gist()
    {
        var parent = Directory.CreateTempSubdirectory("gitdock-gist-").FullName;
        try
        {
            var gh = new Fake();
            var actions = new GistActions(gh);
            Assert.True(actions.Clone("abc1", parent).Ok);
            Assert.Equal("gist clone abc1 " + Path.Combine(parent, "abc1"), gh.Calls.Single());
            Directory.CreateDirectory(Path.Combine(parent, "def2"));
            Assert.False(actions.Clone("def2", parent).Ok);
            Assert.False(actions.Clone("--x", parent).Ok);
            Assert.Single(gh.Calls);
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }
}
