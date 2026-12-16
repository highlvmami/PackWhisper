using PackWhisper.Server.Api;
using Xunit;

namespace PackWhisper.Server.Tests;

public sealed class FolderSummaryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pw-folder-" + Guid.NewGuid().ToString("N"));

    public FolderSummaryTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static string DemoDir()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "content", "demo-pcaps"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir!, "content", "demo-pcaps");
    }

    [Fact]
    public void FindsOnlyCaptureFilesInOrder()
    {
        File.WriteAllText(Path.Combine(_dir, "b.pcap"), "x");
        File.WriteAllText(Path.Combine(_dir, "a.PCAPNG"), "x");
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "x");
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        File.WriteAllText(Path.Combine(_dir, "sub", "c.pcap"), "x");

        var flat = FolderEndpoints.Find(_dir, false, out var truncated);
        Assert.Equal(["a.PCAPNG", "b.pcap"], flat.Select(Path.GetFileName));
        Assert.False(truncated);
        Assert.Equal(3, FolderEndpoints.Find(_dir, true, out _).Count);
    }

    [Fact]
    public async Task SummarizesARealCaptureAndReportsABrokenOne()
    {
        var demo = Directory.EnumerateFiles(DemoDir(), "*.pcap").First();
        var ok = await FolderEndpoints.SummarizeAsync(demo, "demo.pcap", CancellationToken.None);
        Assert.Null(ok.Error);
        Assert.True(ok.Summary!.Packets > 0);
        Assert.True(ok.SizeBytes > 0);

        var broken = Path.Combine(_dir, "broken.pcap");
        File.WriteAllText(broken, "this is not a capture file");
        var bad = await FolderEndpoints.SummarizeAsync(broken, "broken.pcap", CancellationToken.None);
        Assert.Null(bad.Summary);
        Assert.False(string.IsNullOrEmpty(bad.Error));
    }
}
