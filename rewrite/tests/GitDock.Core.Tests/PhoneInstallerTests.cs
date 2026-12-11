using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class PhoneInstallerTests : IDisposable
{
    private const string OnePhone = "List of devices attached\r\nABC123\tdevice\r\n";

    private readonly string _apk = Path.GetTempFileName();

    public void Dispose() => File.Delete(_apk);

    private static FakeToolRunner Adb(string devices, GitResult install)
        => new(args => args[0] == "devices" ? FakeToolRunner.Ok(devices) : install);

    [Fact]
    public void Installs_over_the_old_app_when_a_phone_is_connected()
    {
        var adb = Adb(OnePhone, FakeToolRunner.Ok("Success"));

        var result = new PhoneInstaller(adb).Install(_apk);

        Assert.True(result.Ok);
        Assert.Equal(new[] { "install", "-r", _apk }, adb.Calls[^1].Args);
    }

    [Theory]
    [InlineData("List of devices attached\n")]
    [InlineData("List of devices attached\nABC123\tunauthorized\n")]
    public void Without_a_ready_phone_nothing_is_installed(string devices)
    {
        var adb = Adb(devices, FakeToolRunner.Ok());

        var result = new PhoneInstaller(adb).Install(_apk);

        Assert.False(result.Ok);
        Assert.StartsWith("No phone found.", result.Message);
        Assert.Single(adb.Calls);
    }

    [Fact]
    public void A_different_signing_key_is_explained()
    {
        var adb = Adb(OnePhone, FakeToolRunner.Ok("Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE]"));

        var result = new PhoneInstaller(adb).Install(_apk);

        Assert.False(result.Ok);
        Assert.Contains("Uninstall it once", result.Message);
    }
}
