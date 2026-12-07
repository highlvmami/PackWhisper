using PackWhisper.Deployment;

namespace PackWhisper.Deployment.Tests;

public class VersionAndManifestTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.4", -1)]
    [InlineData("1.10.0", "1.9.9", 1)]
    [InlineData("1.0.0-beta.1", "1.0.0", -1)]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.10", -1)]
    [InlineData("v2.0.0", "2.0.0", 0)]
    public void SemVersion_orders_like_semver(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(SemVersion.Parse(a).CompareTo(SemVersion.Parse(b))));

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.2.3-")]
    [InlineData("a.b.c")]
    public void SemVersion_rejects_garbage(string text) => Assert.False(SemVersion.TryParse(text, out _));

    [Fact]
    public void SemVersion_accepts_assembly_style_versions() =>
        Assert.Equal(SemVersion.Parse("1.2.0"), SemVersion.Parse("1.2.0.0"));

    [Fact]
    public void Manifest_round_trips_through_json()
    {
        var json = TestData.Manifest("1.2.0").ToJson();
        var parsed = UpdateManifest.Parse(json);
        Assert.Equal("1.2.0", parsed.App.Version);
        Assert.Equal(3, parsed.Components.Count);
        Assert.True(parsed.Component("CORE")!.Required);
    }

    [Fact]
    public void Manifest_rejects_http_urls()
    {
        var bad = TestData.Manifest() with
        {
            Components = [TestData.Component("core", required: true) with { Url = "http://example.test/core.zip" }],
        };
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(bad.ToJson()));
    }

    [Fact]
    public void Manifest_rejects_bad_hash_and_ids()
    {
        var badHash = TestData.Manifest(components: [TestData.Component("core", required: true, sha: "abc")]);
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(badHash.ToJson()));
        var badId = TestData.Manifest(components: [TestData.Component("Core/../x", required: true)]);
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(badId.ToJson()));
    }

    [Fact]
    public void Manifest_needs_a_required_component()
    {
        var none = TestData.Manifest(components: [TestData.Component("lessons")]);
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(none.ToJson()));
    }

    [Fact]
    public void Localized_text_falls_back()
    {
        Assert.Equal("Merhaba", new LocalizedText("Merhaba", "").For("en"));
        Assert.Equal("Hello", new LocalizedText("Merhaba", "Hello").For("en"));
        Assert.Equal("Merhaba", new LocalizedText("Merhaba", "Hello").For("tr"));
    }

    [Fact]
    public void Install_state_saves_and_loads_with_string_enums()
    {
        var dir = TestData.TempDir();
        new InstallState
        {
            AppVersion = "1.0.0",
            Kind = InstallKind.Portable,
            Components = [new InstalledComponent("core", "1.0.0", ["a.txt"])],
            Preferences = new SetupPreferences("en", false),
        }.Save(dir);
        Assert.Contains("\"Portable\"", File.ReadAllText(Path.Combine(dir, InstallState.FileName)));
        var loaded = InstallState.TryLoad(dir)!;
        Assert.Equal(InstallKind.Portable, loaded.Kind);
        Assert.Equal("en", loaded.Preferences!.Language);
        Assert.Equal(["a.txt"], loaded.Component("core")!.Files);
    }

    [Fact]
    public void Install_state_reads_the_release_script_format()
    {
        var dir = TestData.TempDir();
        File.WriteAllText(Path.Combine(dir, InstallState.FileName),
            """{"appVersion":"0.2.0","kind":"Portable","allUsers":false,"installedAt":"2026-12-07T10:00:00+00:00","components":[{"id":"core","version":"0.2.0","files":["PackWhisper.exe"]}]}""");
        var state = InstallState.TryLoad(dir)!;
        Assert.Equal(InstallKind.Portable, state.Kind);
        Assert.Equal("0.2.0", state.Component("core")!.Version);
    }
}
