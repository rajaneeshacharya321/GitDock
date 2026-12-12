using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ProjectStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("gitdock-projects-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Own => Path.Combine(_dir, "projects.json");

    private string Old => Path.Combine(_dir, "settings.json");

    [Fact]
    public void Add_names_after_the_folder_or_zip_and_does_not_repeat()
    {
        var store = new ProjectStore(Own);
        store.Load();
        var a = store.Add(Path.Combine(_dir, "app") + Path.DirectorySeparatorChar);
        var z = store.Add(Path.Combine(_dir, "app.zip"));
        Assert.Equal("app", a.Name);
        Assert.Equal("app (2)", z.Name);
        Assert.Same(a, store.Add(Path.Combine(_dir, "app")));
        Assert.Equal(2, store.Projects.Count);
        Assert.Same(a, store.Current);
    }

    [Fact]
    public void Save_and_Load_keep_every_field_and_the_current_one()
    {
        var store = new ProjectStore(Own);
        var p = store.Add(Path.Combine(_dir, "one"));
        store.Add(Path.Combine(_dir, "two"));
        p.Repo = "me/one";
        p.Private = false;
        p.Type = 1;
        p.BeforeCommand = "npm test";
        store.Select(p);
        Assert.True(store.Save());

        var again = new ProjectStore(Own);
        again.Load();

        Assert.Equal(2, again.Projects.Count);
        Assert.Equal("one", again.Current!.Name);
        Assert.Equal("me/one", again.Current.Repo);
        Assert.False(again.Current.Private);
        Assert.Equal(1, again.Current.Type);
        Assert.Equal("npm test", again.Current.BeforeCommand);
        Assert.Equal("17", again.Current.Java);
    }

    [Fact]
    public void First_load_imports_the_old_file_without_changing_it()
    {
        const string json = """
            {"current":"Game","projects":[
              {"name":"Pendrive Sync","source":"C:\\x.zip"},
              {"name":"Game","source":"C:\\game","type":2,"wf":"ci.yml","future":"kept"},
              {"name":"Broken","source":"C:\\b","type":"not a number"}]}
            """;
        File.WriteAllText(Old, json);
        var store = new ProjectStore(Own, Old);
        store.Load();

        var game = Assert.Single(store.Projects);
        Assert.Equal("ci.yml", game.Workflow);
        Assert.True(game.Upload);
        Assert.True(store.Save());
        Assert.Equal(json, File.ReadAllText(Old));
        Assert.Contains("\"future\": \"kept\"", File.ReadAllText(Own));
    }

    [Fact]
    public void A_damaged_file_is_kept_aside()
    {
        File.WriteAllText(Own, "{oops");
        var store = new ProjectStore(Own);
        store.Load();
        Assert.Empty(store.Projects);
        Assert.Equal("{oops", File.ReadAllText(Own + ".bad"));
    }

    [Fact]
    public void Remove_picks_the_next_project()
    {
        var store = new ProjectStore(Own);
        var a = store.Add(Path.Combine(_dir, "a"));
        var b = store.Add(Path.Combine(_dir, "b"));
        store.Select(a);
        store.Remove(a);
        Assert.Same(b, store.Current);
        store.Remove(b);
        Assert.Null(store.Current);
    }
}
