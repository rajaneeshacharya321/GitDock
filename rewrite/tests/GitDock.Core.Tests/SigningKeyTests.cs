using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class SigningKeyTests : IDisposable
{
    private readonly string _project = Path.Combine(Path.GetTempPath(), "gd-key-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_project)) Directory.Delete(_project, recursive: true);
    }

    /// <summary>A keytool that writes the file named after -keystore, like the real one.</summary>
    private static FakeToolRunner WritingKeytool() => new(args =>
    {
        File.WriteAllText(args[args.ToList().IndexOf("-keystore") + 1], "key");
        return FakeToolRunner.Ok();
    });

    [Fact]
    public void The_key_goes_in_the_app_folder_when_there_is_one()
    {
        Directory.CreateDirectory(Path.Combine(_project, "app"));

        var r = new SigningKey(WritingKeytool()).Create(_project);

        Assert.True(r.Ok);
        Assert.True(r.Created);
        Assert.Equal(Path.Combine(_project, "app", "debug.keystore"), r.Path);
        Assert.True(File.Exists(r.Path));
    }

    [Fact]
    public void Without_an_app_folder_the_key_goes_in_the_top_folder_and_the_folder_is_created()
    {
        var r = new SigningKey(WritingKeytool()).Create(_project);

        Assert.Equal(Path.Combine(_project, "debug.keystore"), r.Path);
        Assert.True(r.Created);
    }

    [Fact]
    public void An_existing_key_is_kept_and_keytool_is_not_run()
    {
        Directory.CreateDirectory(_project);
        File.WriteAllText(Path.Combine(_project, "debug.keystore"), "old");
        var keytool = WritingKeytool();

        var r = new SigningKey(keytool).Create(_project);

        Assert.True(r.Ok);
        Assert.False(r.Created);
        Assert.Empty(keytool.Calls);
        Assert.Equal("old", File.ReadAllText(r.Path));
    }

    [Fact]
    public void The_key_is_the_standard_android_debug_key()
    {
        var keytool = WritingKeytool();

        new SigningKey(keytool).Create(_project);

        var args = keytool.Calls.Single().Args;
        Assert.Contains("androiddebugkey", args);
        Assert.Equal("RSA", args[args.ToList().IndexOf("-keyalg") + 1]);
        Assert.Equal("CN=Android Debug,O=Android,C=US", args[args.ToList().IndexOf("-dname") + 1]);
    }

    [Fact]
    public void A_missing_keytool_gets_the_install_hint()
    {
        var keytool = new FakeToolRunner(_ => new GitResult(-1, "", "Could not start git (keytool): not found"));

        var r = new SigningKey(keytool).Create(_project);

        Assert.False(r.Ok);
        Assert.Equal(SigningKey.InstallHint, r.Message);
    }

    [Fact]
    public void A_failing_keytool_says_why()
    {
        var keytool = new FakeToolRunner(_ => FakeToolRunner.Fail("keystore was tampered"));

        var r = new SigningKey(keytool).Create(_project);

        Assert.False(r.Ok);
        Assert.Contains("keystore was tampered", r.Message);
    }

    [Fact]
    public void A_keytool_that_writes_nothing_is_a_failure()
    {
        var r = new SigningKey(new FakeToolRunner(_ => FakeToolRunner.Ok())).Create(_project);

        Assert.False(r.Ok);
        Assert.Contains("missing", r.Message);
    }
}
