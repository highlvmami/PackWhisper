using PackWhisper.Deployment;

namespace PackWhisper.Deployment.Tests;

public class SilentOptionsTests
{
    [Fact]
    public void Normal_start_is_not_silent()
    {
        Assert.Null(SilentOptions.Parse([]));
        Assert.Null(SilentOptions.Parse(["--uninstall"]));
    }

    [Theory]
    [InlineData("/S")]
    [InlineData("/silent")]
    [InlineData("/VERYSILENT")]
    [InlineData("--silent")]
    [InlineData("--quiet")]
    public void Silent_flags_are_recognised_in_any_case(string flag)
    {
        Assert.NotNull(SilentOptions.Parse([flag, "--accept-license"]));
    }

    [Fact]
    public void Options_are_read_with_space_or_equals()
    {
        var o = SilentOptions.Parse(["/S", "--accept-license", "--dir", @"C:\Tools\PW", "--components=cli,geoip", "--all-users", "--no-desktop-shortcut", "--lang", "en"])!;
        Assert.True(o.AcceptLicense);
        Assert.True(o.AllUsers);
        Assert.Equal(@"C:\Tools\PW", o.InstallDirectory);
        Assert.Equal(["cli", "geoip"], o.Components);
        Assert.False(o.DesktopShortcut);
        Assert.True(o.StartMenuShortcut);
        Assert.Equal("en", o.Language);
        Assert.Empty(o.Unknown);
    }

    [Fact]
    public void Dir_with_equals_keeps_the_path_and_drops_quotes()
    {
        Assert.Equal(@"C:\Program Files\PW", SilentOptions.Parse(["/S", "/DIR=\"C:\\Program Files\\PW\""])!.InstallDirectory);
    }

    [Fact]
    public void Unknown_arguments_are_reported_instead_of_ignored()
    {
        var o = SilentOptions.Parse(["/S", "--frobnicate"])!;
        Assert.Equal(["--frobnicate"], o.Unknown);
    }

    [Fact]
    public void Uninstall_can_be_silent()
    {
        var o = SilentOptions.Parse(["--silent", "--uninstall", "--delete-data"])!;
        Assert.True(o.Uninstall);
        Assert.True(o.DeleteData);
    }
}
