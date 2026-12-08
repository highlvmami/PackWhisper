using PackWhisper.Deployment;

namespace PackWhisper.Deployment.Tests;

public class PlannerTests
{
    private static InstallState Installed(params (string Id, string Version)[] components) => new()
    {
        AppVersion = "1.0.0",
        Components = components.Select(c => new InstalledComponent(c.Id, c.Version, [])).ToList(),
    };

    [Fact]
    public void No_update_when_current_is_latest()
    {
        var result = UpdatePlanner.Plan(TestData.Manifest("1.0.0"), SemVersion.Parse("1.0.0"), null, null);
        Assert.False(result.UpdateAvailable);
    }

    [Fact]
    public void Only_changed_installed_components_are_downloaded()
    {
        var manifest = TestData.Manifest("1.1.0", null,
            TestData.Component("core", "1.1.0", required: true),
            TestData.Component("lessons", "1.0.0"),
            TestData.Component("ctf", "1.1.0"));
        var result = UpdatePlanner.Plan(manifest, SemVersion.Parse("1.0.0"), Installed(("core", "1.0.0"), ("lessons", "1.0.0")), null);
        Assert.True(result.UpdateAvailable);
        Assert.Equal(["core"], result.ComponentsToDownload.Select(c => c.Id));
    }

    [Fact]
    public void A_required_component_missing_from_the_install_is_downloaded()
    {
        var manifest = TestData.Manifest("1.1.0", null,
            TestData.Component("core", "1.1.0", required: true),
            TestData.Component("runtime", "1.0.0", required: true),
            TestData.Component("ctf", "1.1.0"));
        var result = UpdatePlanner.Plan(manifest, SemVersion.Parse("1.0.0"), Installed(("core", "1.0.0")), null);
        Assert.Equal(["core", "runtime"], result.ComponentsToDownload.Select(c => c.Id));
    }

    [Fact]
    public void Below_min_supported_is_mandatory_and_cannot_be_skipped()
    {
        var result = UpdatePlanner.Plan(TestData.Manifest("2.0.0", "1.5.0"), SemVersion.Parse("1.0.0"), null, skippedVersion: "2.0.0");
        Assert.True(result.Mandatory);
        Assert.True(result.UpdateAvailable);
        Assert.False(result.SkippedByUser);
    }

    [Fact]
    public void Skipped_version_is_not_offered_again()
    {
        var result = UpdatePlanner.Plan(TestData.Manifest("2.0.0"), SemVersion.Parse("1.0.0"), null, skippedVersion: "2.0.0");
        Assert.False(result.UpdateAvailable);
        Assert.True(result.SkippedByUser);
    }

    [Theory]
    [InlineData(SetupType.Full, new[] { "core", "lessons", "ctf" })]
    [InlineData(SetupType.Recommended, new[] { "core", "lessons" })]
    [InlineData(SetupType.Custom, new[] { "core" })]
    public void Setup_types_select_components(SetupType type, string[] expected) =>
        Assert.Equal(expected.Order(), SetupPlanner.Select(TestData.Manifest(), type).Order());

    [Fact]
    public void Required_components_cannot_be_unselected()
    {
        var manifest = TestData.Manifest();
        var selection = SetupPlanner.Select(manifest, SetupType.Full);
        var next = SetupPlanner.Toggle(manifest, selection, "core", false);
        Assert.Contains("core", next);
        next = SetupPlanner.Toggle(manifest, next, "ctf", false);
        Assert.DoesNotContain("ctf", next);
    }

    [Fact]
    public void Totals_and_estimate()
    {
        var manifest = TestData.Manifest();
        var totals = SetupPlanner.Totals(manifest, SetupPlanner.Select(manifest, SetupType.Full), measuredBytesPerSecond: 1000);
        Assert.Equal(3000, totals.DownloadBytes);
        Assert.Equal(9000, totals.InstalledBytes);
        Assert.Equal(TimeSpan.FromSeconds(3), totals.EstimatedDownload);
    }

    [Fact]
    public void Totals_skip_already_installed_versions()
    {
        var manifest = TestData.Manifest();
        var totals = SetupPlanner.Totals(manifest, SetupPlanner.Select(manifest, SetupType.Full), null, Installed(("core", "1.0.0")));
        Assert.Equal(2000, totals.DownloadBytes);
        Assert.Null(totals.EstimatedDownload);
    }

    [Fact]
    public void Free_space_check_keeps_a_margin()
    {
        var totals = new SetupTotals(DownloadBytes: 10, InstalledBytes: 100, null);
        Assert.False(SetupPlanner.HasEnoughSpace(200, totals));
        Assert.True(SetupPlanner.HasEnoughSpace(60L * 1024 * 1024, totals));
    }

    [Fact]
    public void Installer_self_update_only_for_newer_versions()
    {
        Assert.True(SetupPlanner.InstallerNeedsUpdate(TestData.Manifest("1.1.0"), SemVersion.Parse("1.0.0")));
        Assert.False(SetupPlanner.InstallerNeedsUpdate(TestData.Manifest("1.0.0"), SemVersion.Parse("1.0.0")));
    }

    [Fact]
    public void Transfer_stats_smooth_speed_and_estimate_remaining()
    {
        var now = TimeSpan.Zero;
        var stats = new TransferStats(10_000, () => now);
        now = TimeSpan.FromSeconds(1);
        var p = stats.Report(1000);
        Assert.Equal(1000, p.BytesPerSecond, 3);
        Assert.Equal(TimeSpan.FromSeconds(9), p.Remaining);
        now = TimeSpan.FromSeconds(2);
        p = stats.Report(4000); // instant 3000 B/s, EMA 0.7*1000 + 0.3*3000 = 1600
        Assert.Equal(1600, p.BytesPerSecond, 3);
        Assert.Equal(0.4, p.Fraction, 3);
    }
}
