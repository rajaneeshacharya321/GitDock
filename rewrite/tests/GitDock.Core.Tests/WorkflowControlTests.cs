using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class WorkflowControlTests
{
    private sealed class Fake(string output, int code = 0, string error = "") : IToolRunner
    {
        public List<string> Calls { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            Calls.Add(string.Join(' ', arguments));
            return new GitResult(code, output, error);
        }
    }

    [Fact]
    public void List_reads_state_as_on_or_off()
    {
        var gh = new Fake("""[{"id":5,"name":"Build","path":".github/workflows/build.yml","state":"active"},{"id":6,"name":"Old","path":".github/workflows/old.yml","state":"disabled_manually"}]""");

        var list = new WorkflowControl(gh).List("me/app");

        Assert.True(list.Ok);
        Assert.Equal("workflow list -R me/app --all --json id,name,path,state", gh.Calls.Single());
        Assert.Equal(new[] { true, false }, list.Workflows.Select(w => w.IsOn));
        Assert.Equal("Old  (.github/workflows/old.yml)  [off]", list.Workflows[1].Label);
    }

    [Fact]
    public void List_says_so_when_there_are_no_workflows_or_the_answer_is_bad()
    {
        Assert.Equal("This repository has no workflows yet.", new WorkflowControl(new Fake("[]")).List("me/app").Message);
        Assert.False(new WorkflowControl(new Fake("nope")).List("me/app").Ok);
        Assert.False(new WorkflowControl(new Fake("", 1, "boom")).List("me/app").Ok);
    }

    [Theory]
    [InlineData("main", "", null)]
    [InlineData("  v1.0 ", "a=1\n\nb=two words", null)]
    [InlineData("", "", "Type the branch or tag to run on.")]
    [InlineData("-x", "", "That branch or tag name is not valid.")]
    [InlineData("my branch", "", "That branch or tag name is not valid.")]
    [InlineData("main", "novalue", "\"novalue\" must look like name=value.")]
    [InlineData("main", "=x", "\"=x\" must look like name=value.")]
    [InlineData("main", "a b=1", "\"a b=1\" must look like name=value.")]
    public void Check_finds_the_first_problem(string refName, string inputs, string? expected)
        => Assert.Equal(expected, WorkflowControl.Check(refName, inputs));

    [Fact]
    public void Run_sends_every_input_as_its_own_argument()
    {
        var gh = new Fake("");

        var result = new WorkflowControl(gh).Run("me/app", 5, " main ", "mode=fast\r\nnote=a=b\n");

        Assert.True(result.Ok);
        Assert.Equal("workflow run 5 -R me/app --ref main -f mode=fast -f note=a=b", gh.Calls.Single());
    }

    [Fact]
    public void Run_refuses_a_bad_form_without_calling_gh()
    {
        var gh = new Fake("");

        var result = new WorkflowControl(gh).Run("me/app", 5, "", "");

        Assert.False(result.Ok);
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void Run_explains_a_missing_dispatch_trigger()
    {
        var gh = new Fake("", 1, "HTTP 422: Workflow does not have 'workflow_dispatch' trigger");

        var result = new WorkflowControl(gh).Run("me/app", 5, "main", "");

        Assert.False(result.Ok);
        Assert.Contains("workflow_dispatch", result.Message);
    }

    [Fact]
    public void Turning_on_and_off_names_the_workflow_and_repository()
    {
        var gh = new Fake("");
        var control = new WorkflowControl(gh);

        Assert.Equal("Workflow turned on.", control.SetEnabled("me/app", 5, true).Message);
        Assert.Equal("Workflow turned off.", control.SetEnabled("me/app", 5, false).Message);
        Assert.Equal(new[] { "workflow enable 5 -R me/app", "workflow disable 5 -R me/app" }, gh.Calls);
    }
}
