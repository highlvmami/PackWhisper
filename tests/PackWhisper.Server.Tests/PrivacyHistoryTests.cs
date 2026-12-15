using PackWhisper.Core.Branding;
using PackWhisper.Insights.Analysis;
using PackWhisper.Server.Api;
using PackWhisper.Server.Hosting;

namespace PackWhisper.Server.Tests;

public class PrivacyHistoryTests
{
    private static PrivacyHistory Create(out string dir)
    {
        dir = Directory.CreateTempSubdirectory("pwprivacy").FullName;
        var options = new ServerOptions { Paths = new AppPaths(dir, false) };
        return new PrivacyHistory(options, null!, new TrackerService(options));
    }

    private static PrivacyRecord Rec(int i) => new(DateTimeOffset.UtcNow.AddMinutes(i), 60, [new PrivacyApp("chrome.exe", i, 2, new Dictionary<string, int> { ["ads"] = i })], new Dictionary<string, int> { ["http"] = 1 });

    [Fact]
    public void Records_are_kept_in_order_and_can_be_cleared()
    {
        var h = Create(out var dir);
        try
        {
            h.Add(Rec(1)); h.Add(Rec(2));
            Assert.Equal([1, 2], h.Load().Select(r => r.Apps[0].Trackers));
            h.Clear();
            Assert.Empty(h.Load());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Only_the_newest_records_are_kept()
    {
        var h = Create(out var dir);
        try
        {
            for (var i = 0; i < PrivacyHistory.MaxRecords + 5; i++) h.Add(Rec(i));
            var all = h.Load();
            Assert.Equal(PrivacyHistory.MaxRecords, all.Count);
            Assert.Equal(5, all[0].Apps[0].Trackers);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_capture_without_connections_leaves_no_record()
    {
        var input = new AnalysisInput { Connections = [], Events = [], Packets = [], CountryOf = _ => null, NameOf = _ => null };
        Assert.Null(PrivacyHistory.Summarize(input, TrackerList.Empty, DateTimeOffset.UtcNow));
    }
}
