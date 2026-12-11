using PackWhisper.Core.Branding;
using PackWhisper.Server.Api;
using PackWhisper.Server.Hosting;

namespace PackWhisper.Server.Tests;

public class HealthHistoryTests
{
    private static HealthHistory Create(out string dir)
    {
        dir = Directory.CreateTempSubdirectory("pwhealth").FullName;
        // The session manager is only needed for the event hook, which these tests do not use.
        return new HealthHistory(new ServerOptions { Paths = new AppPaths(dir, false) }, null!);
    }

    [Fact]
    public void Keeps_numbers_of_real_captures_and_skips_tiny_ones()
    {
        var history = Create(out _);
        Assert.False(history.Add(new HealthRecord(DateTimeOffset.UtcNow, 5, 10, 1000, 20, 0, 90)));
        Assert.True(history.Add(new HealthRecord(DateTimeOffset.UtcNow, 120, 5000, 1_000_000, 23.5, 0.4, 88)));
        var loaded = history.Load();
        Assert.Single(loaded);
        Assert.Equal(23.5, loaded[0].AvgRttMs);
    }

    [Fact]
    public void Keeps_only_the_newest_records_and_clear_empties_the_file()
    {
        var history = Create(out var dir);
        for (var i = 0; i < HealthHistory.MaxRecords + 20; i++) history.Add(new HealthRecord(DateTimeOffset.UtcNow.AddMinutes(i), 60, 100, 1000, i, 0, 80));
        var loaded = history.Load();
        Assert.Equal(HealthHistory.MaxRecords, loaded.Count);
        Assert.Equal(HealthHistory.MaxRecords + 19, loaded[^1].AvgRttMs);

        history.Clear();
        Assert.Empty(history.Load());
        Assert.False(File.Exists(Path.Combine(dir, "health-history.json")));
    }
}
