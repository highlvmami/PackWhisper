using PackWhisper.Core.Settings;

namespace PackWhisper.Core.Tests;

/// <summary>Stage 6 settings: recent files (P16), columns (P10), colouring rules (P9), layout (P15).</summary>
public class Stage6CoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Recent_files_are_newest_first_without_duplicates_and_capped()
    {
        var s = AppSettings.Defaults;
        s = s.WithRecentFile("a.pcap", @"C:\a.pcap", Now);
        s = s.WithRecentFile("b.pcap", @"C:\b.pcap", Now.AddMinutes(1));
        s = s.WithRecentFile("A.pcap", @"c:\A.PCAP", Now.AddMinutes(2));
        Assert.Equal(["A.pcap", "b.pcap"], s.RecentFiles.Select(r => r.Name));

        for (var i = 0; i < 30; i++) s = s.WithRecentFile($"f{i}.pcap", $@"C:\f{i}.pcap", Now.AddHours(i));
        Assert.Equal(AppSettings.MaxRecentFiles, s.RecentFiles.Count);
        Assert.Equal("f29.pcap", s.RecentFiles[0].Name);
    }

    [Fact]
    public void Uploaded_files_without_a_path_are_listed_once_by_name()
    {
        var s = AppSettings.Defaults.WithRecentFile("x.pcap", null, Now).WithRecentFile("x.pcap", null, Now.AddMinutes(1));
        Assert.Single(s.RecentFiles);
        Assert.Null(s.RecentFiles[0].Path);
    }

    [Fact]
    public void Normalize_repairs_layout_columns_and_rules()
    {
        var broken = (AppSettings.Defaults with
        {
            Layout = new LayoutSetting(LeftWidth: 5, RightWidth: 99999),
            PacketColumns = [new ColumnSetting("", 100), new ColumnSetting("no", 1), new ColumnSetting("field", 5000, "ip.ttl")],
            ColoringRules = [new ColoringRule("empty", "  ", "#fff"), new ColoringRule("dns", "dns", "#eab308")],
            AlertRules = [new AlertRule("blank", " "), new AlertRule("ssh", "port:22")],
        }).Normalize();

        Assert.Equal(160, broken.Layout.LeftWidth);
        Assert.Equal(900, broken.Layout.RightWidth);
        Assert.Equal(2, broken.PacketColumns!.Count);
        Assert.Equal(30, broken.PacketColumns[0].Width);
        Assert.Equal(2000, broken.PacketColumns[1].Width);
        Assert.Single(broken.ColoringRules!);
        Assert.Single(broken.AlertRules!);
    }
}
