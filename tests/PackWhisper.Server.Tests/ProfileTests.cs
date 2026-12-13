using PackWhisper.Core.Settings;
using PackWhisper.Server.Api;
using PackWhisper.Server.Storage;

namespace PackWhisper.Server.Tests;

public class ProfileTests
{
    [Fact]
    public async Task Delete_removes_a_profile_and_falls_back_to_default()
    {
        using var store = SqliteSettingsStore.OpenInMemory();
        await store.SetActiveProfileAsync("work");
        await store.SaveAsync(AppSettings.Defaults);
        Assert.Contains("work", await store.ListProfilesAsync());

        Assert.True(await store.DeleteProfileAsync("work"));
        Assert.DoesNotContain("work", await store.ListProfilesAsync());
        Assert.Equal(ISettingsStore.DefaultProfile, await store.GetActiveProfileAsync());
    }

    [Fact]
    public async Task The_default_profile_cannot_be_deleted()
    {
        using var store = SqliteSettingsStore.OpenInMemory();
        Assert.False(await store.DeleteProfileAsync("default"));
    }

    [Fact]
    public void Exported_profiles_drop_machine_specific_values()
    {
        var s = AppSettings.Defaults with
        {
            LastInterfaceId = "eth0",
            SkippedVersion = "1.0.0",
            RecentFiles = [new RecentFile("a.pcap", @"C:\a.pcap", DateTimeOffset.UtcNow)],
            Theme = ThemeMode.Light,
        };
        var p = ProfileEndpoints.Portable(s);
        Assert.Null(p.LastInterfaceId);
        Assert.Null(p.SkippedVersion);
        Assert.Empty(p.RecentFiles);
        Assert.Equal(ThemeMode.Light, p.Theme);
    }

    [Theory]
    [InlineData("Ders", true)]
    [InlineData("", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    public void Profile_names_are_validated(string name, bool ok) => Assert.Equal(ok, ProfileEndpoints.ValidName(name));

    [Fact]
    public void Built_in_profiles_are_valid_after_normalising()
    {
        foreach (var id in ProfileEndpoints.BuiltIn)
        {
            var s = ProfileEndpoints.BuiltInSettings(id);
            Assert.Equal(s.RingBufferMegabytes, s.Normalize().RingBufferMegabytes);
        }
        Assert.Equal(ThemeMode.Light, ProfileEndpoints.BuiltInSettings("presentation").Theme);
    }
}

public class DemoTests
{
    [Fact]
    public void Demo_ids_are_limited_to_files_in_the_demo_folder()
    {
        var root = Directory.CreateTempSubdirectory("pwdemo").FullName;
        var dir = Path.Combine(root, "content", "demo-pcaps");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "a.pcap"), [1]);
        File.WriteAllBytes(Path.Combine(dir, "notes.txt"), [1]);

        Assert.Equal(["a"], DemoEndpoints.List(root));
        Assert.NotNull(DemoEndpoints.Resolve(root, "a"));
        Assert.Null(DemoEndpoints.Resolve(root, "notes"));
        Assert.Null(DemoEndpoints.Resolve(root, "../../etc/passwd"));
        Assert.Empty(DemoEndpoints.List(Path.Combine(root, "missing")));
    }
}
