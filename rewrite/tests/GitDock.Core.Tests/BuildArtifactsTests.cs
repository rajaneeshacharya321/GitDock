using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class BuildArtifactsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("gitdock-test-").FullName;
    private static readonly BuildRun Run = new(5, "abc", "completed", "success", 7);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A gh that "downloads" the given files into the folder named after -D.</summary>
    private static FakeToolRunner Gh(params string[] files)
        => new(args =>
        {
            var target = args[^1];
            foreach (var file in files)
            {
                var path = Path.Combine(target, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "x");
            }
            return FakeToolRunner.Ok();
        });

    private BuildArtifacts Artifacts(FakeToolRunner gh)
        => new(gh, _root, () => new DateTime(2026, 3, 4, 5, 6, 0));

    [Fact]
    public void One_apk_is_named_after_the_app_and_the_time()
    {
        var result = Artifacts(Gh("app-apk/app-debug.apk")).Download("me/my repo", Run, "My App!", requireApk: true);

        Assert.True(result.Ok);
        var apk = Assert.Single(result.Apks);
        Assert.Equal(Path.Combine(_root, "my-repo", "My App_2026-03-04_0506.apk"), apk.Path);
        Assert.True(File.Exists(apk.Path));
        Assert.Equal(apk.Path, result.Show);
    }

    [Fact]
    public void Apks_with_the_same_file_name_are_all_kept()
    {
        var result = Artifacts(Gh("a/app.apk", "b/app.apk")).Download("me/tool", Run, "", requireApk: true);

        Assert.Equal(
            new[] { "tool_2026-03-04_0506_app.apk", "tool_2026-03-04_0506_app_2.apk" },
            result.Apks.Select(a => Path.GetFileName(a.Path)));
    }

    [Fact]
    public void Other_files_go_into_a_folder_for_the_run()
    {
        var result = Artifacts(Gh("out/sub/report.txt")).Download("me/tool", Run, "", requireApk: false);

        var folder = Path.Combine(_root, "tool", "run-7_2026-03-04_0506");
        Assert.True(result.Ok);
        Assert.Equal(folder, result.Show);
        Assert.True(File.Exists(Path.Combine(folder, "out", "sub", "report.txt")));
    }

    [Fact]
    public void An_android_build_without_an_apk_fails()
    {
        var result = Artifacts(Gh("out/report.txt")).Download("me/tool", Run, "", requireApk: true);

        Assert.False(result.Ok);
        Assert.Equal("The build finished but no APK was found in the result.", result.Message);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_run_with_nothing_to_download_is_only_a_failure_when_an_apk_was_expected(bool requireApk, bool ok)
    {
        var gh = new FakeToolRunner(_ => FakeToolRunner.Fail("no valid artifacts found to download"));

        var result = Artifacts(gh).Download("me/tool", Run, "", requireApk);

        Assert.Equal(ok, result.Ok);
        Assert.Null(result.Show);
    }

    [Fact]
    public void Another_download_error_is_reported()
    {
        var gh = new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 500"));

        var error = Assert.Throws<GitException>(() => Artifacts(gh).Download("me/tool", Run, "", requireApk: false));

        Assert.Contains("HTTP 500", error.Message);
    }
}
