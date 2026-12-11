using System.IO.Compression;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class BuildSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gitdock-bs-" + Guid.NewGuid().ToString("N"));

    public BuildSourceTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Folder(string name, params string[] files)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        foreach (var f in files)
        {
            var path = Path.Combine(dir, f.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }
        return dir;
    }

    private string Zip(string name, params string[] entries)
    {
        var path = Path.Combine(_root, name);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var e in entries) archive.CreateEntry(e);
        return path;
    }

    [Theory]
    [InlineData("My App (final)", "My-App-final")]
    [InlineData("  ..weird name..  ", "weird-name")]
    [InlineData("***", "project")]
    [InlineData("", "project")]
    public void SafeName_keeps_only_safe_characters(string text, string expected)
        => Assert.Equal(expected, BuildSource.SafeName(text));

    [Theory]
    [InlineData("shop-app (2)", "shop-app")]
    [InlineData("shop_app-3", "shop_app")]
    [InlineData("shop app", "shop-app")]
    [InlineData("2048", "2048")]
    public void RepoFromName_drops_a_trailing_download_number(string leaf, string expected)
        => Assert.Equal(expected, BuildSource.RepoFromName(leaf));

    [Theory]
    [InlineData("https://github.com/ann/shop.git", "ann/shop")]
    [InlineData("git@github.com:ann/shop.git", "ann/shop")]
    [InlineData("https://github.com/ann/shop", "ann/shop")]
    [InlineData("https://gitlab.com/ann/shop.git", null)]
    [InlineData("", null)]
    public void RepoFromRemoteUrl_reads_github_addresses(string url, string? expected)
        => Assert.Equal(expected, BuildSource.RepoFromRemoteUrl(url));

    [Fact]
    public void A_zip_is_worked_on_in_a_folder_named_after_the_repository()
    {
        Assert.Equal(Path.Combine("work", "shop"), BuildSource.WorkFolder("x.zip", "ann/shop", "work"));
        Assert.Equal(Path.Combine("work", "project"), BuildSource.WorkFolder("x.zip", "", "work"));
        Assert.Equal("code", BuildSource.WorkFolder("code", "ann/shop", "work"));
    }

    [Fact]
    public void A_missing_or_empty_source_gives_nothing()
    {
        Assert.Null(BuildSource.Inspect(null, "", BuildType.CommitOnly, null));
        Assert.Null(BuildSource.Inspect(Path.Combine(_root, "nope"), "", BuildType.CommitOnly, null));
        Assert.Null(BuildSource.Inspect(Path.Combine(_root, "nope.zip"), "", BuildType.CommitOnly, null));
    }

    [Fact]
    public void An_android_folder_picks_the_android_build_and_a_repo_name_from_the_folder()
    {
        var dir = Folder("Shop App (2)", "settings.gradle.kts");

        var info = BuildSource.Inspect(dir, "", BuildType.CommitOnly, null)!;

        Assert.False(info.IsZip);
        Assert.True(info.IsAndroid);
        Assert.Equal(BuildType.AndroidApk, info.Type);
        Assert.Equal("Shop-App", info.Repo);
        Assert.Equal("build.yml", info.Workflow);
    }

    [Fact]
    public void A_folder_with_workflows_picks_the_best_one_and_the_existing_workflow_type()
    {
        var dir = Folder("tool", ".github/workflows/lint.yml", ".github/workflows/release.yaml");

        var info = BuildSource.Inspect(dir, "", BuildType.CommitOnly, "build.yml")!;

        Assert.False(info.IsAndroid);
        Assert.Equal(BuildType.ExistingWorkflow, info.Type);
        Assert.Equal("release.yaml", info.Workflow);
        Assert.Equal(new[] { "lint.yml", "release.yaml" }, info.Workflows);
    }

    [Fact]
    public void A_typed_workflow_that_exists_is_kept()
    {
        var dir = Folder("tool", ".github/workflows/lint.yml", ".github/workflows/release.yml");

        var info = BuildSource.Inspect(dir, "", BuildType.ExistingWorkflow, "lint.yml")!;

        Assert.Equal("lint.yml", info.Workflow);
    }

    [Fact]
    public void A_build_type_the_person_already_chose_is_not_replaced()
    {
        var dir = Folder("shop", "settings.gradle");

        var info = BuildSource.Inspect(dir, "", BuildType.ExistingWorkflow, null)!;

        Assert.Equal(BuildType.ExistingWorkflow, info.Type);
    }

    [Fact]
    public void The_typed_repository_wins_over_the_origin_and_the_origin_over_the_folder_name()
    {
        var dir = Folder("shop");

        Assert.Equal("me/typed", BuildSource.Inspect(dir, " me/typed ", BuildType.CommitOnly, null, _ => "https://github.com/ann/shop.git")!.Repo);
        Assert.Equal("ann/shop", BuildSource.Inspect(dir, "", BuildType.CommitOnly, null, _ => "https://github.com/ann/shop.git")!.Repo);
        Assert.Equal("shop", BuildSource.Inspect(dir, "", BuildType.CommitOnly, null, _ => null)!.Repo);
    }

    [Fact]
    public void A_zip_is_read_without_unpacking_it()
    {
        var zip = Zip("Shop App-3.zip", "shop/settings.gradle", "shop/.github/workflows/build.yml", "shop/app/main.kt");

        var info = BuildSource.Inspect(zip, "", BuildType.CommitOnly, null, _ => "https://github.com/ann/never-used.git")!;

        Assert.True(info.IsZip);
        Assert.True(info.IsAndroid);
        Assert.Equal(BuildType.AndroidApk, info.Type);
        Assert.Equal("Shop-App", info.Repo);
        Assert.Equal(new[] { "build.yml" }, info.Workflows);
    }

    [Fact]
    public void A_zip_that_cannot_be_read_is_still_inspected()
    {
        var bad = Path.Combine(_root, "broken.zip");
        File.WriteAllText(bad, "not a zip");

        var info = BuildSource.Inspect(bad, "", BuildType.CommitOnly, null)!;

        Assert.True(info.IsZip);
        Assert.False(info.IsAndroid);
        Assert.Empty(info.Workflows);
        Assert.Equal("broken", info.Repo);
    }
}
