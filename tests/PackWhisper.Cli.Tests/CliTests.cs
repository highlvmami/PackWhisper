using PackWhisper.Core.Packets;
using System.Text.Json;
using PackWhisper.Cli;

namespace PackWhisper.Cli.Tests;

public class CliTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await new CliApp(o, e, true).RunAsync(args);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public async Task Version_and_help_succeed()
    {
        Assert.Equal(0, (await Run("version")).Code);
        Assert.Equal(0, (await Run("help")).Code);
    }

    [Fact]
    public async Task Unknown_command_is_a_usage_error()
    {
        var r = await Run("nonsense");
        Assert.Equal(1, r.Code);
    }

    [Fact]
    public async Task Missing_file_gives_file_error()
    {
        Assert.Equal(3, (await Run("read", Fixture("does-not-exist.pcap"))).Code);
    }

    [Fact]
    public async Task Read_lists_packets()
    {
        var r = await Run("read", Fixture("tcp-http-ipv4.pcap"));
        Assert.Equal(0, r.Code);
        Assert.False(string.IsNullOrWhiteSpace(r.Out));
    }

    [Fact]
    public async Task Summary_json_is_valid_json()
    {
        var r = await Run("summary", Fixture("tcp-http-ipv4.pcap"), "--json");
        Assert.Equal(0, r.Code);
        using var doc = JsonDocument.Parse(r.Out);
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
    }

    [Fact]
    public async Task Stats_conversations_csv_has_header()
    {
        var r = await Run("stats", "conversations", Fixture("tcp-http-ipv4.pcap"), "--csv");
        Assert.Equal(0, r.Code);
        Assert.Contains(",", r.Out);
    }

    [Fact]
    public async Task Subnet_calculates()
    {
        var r = await Run("subnet", "192.168.1.0/24");
        Assert.Equal(0, r.Code);
        Assert.Contains("255.255.255.0", r.Out);
    }

    [Fact]
    public async Task Anonymize_writes_a_readable_file()
    {
        var dst = Path.Combine(Path.GetTempPath(), $"pw-cli-{Guid.NewGuid():N}.pcap");
        try
        {
            var r = await Run("anonymize", Fixture("tcp-http-ipv4.pcap"), dst);
            Assert.Equal(0, r.Code);
            Assert.True(new FileInfo(dst).Length > 24);
            Assert.Equal(0, (await Run("read", dst)).Code);
        }
        finally { File.Delete(dst); }
    }
}

public class CliEditTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static async Task<(int Code, string Out)> Run(params string[] args)
    {
        var o = new StringWriter();
        var code = await new CliApp(o, new StringWriter(), true).RunAsync(args);
        return (code, o.ToString());
    }

    private static async Task<int> Count(string path)
    {
        var o = new StringWriter();
        await new CliApp(o, new StringWriter(), true).RunAsync(["summary", path, "--json"]);
        using var doc = JsonDocument.Parse(o.ToString());
        foreach (var name in new[] { "packets", "packetCount", "Packets" })
            if (doc.RootElement.TryGetProperty(name, out var v)) return v.GetInt32();
        throw new InvalidOperationException(o.ToString());
    }

    [Fact]
    public async Task Merge_split_shift_and_convert_round_trip()
    {
        var dir = Directory.CreateTempSubdirectory("pwedit").FullName;
        try
        {
            var src = Fixture("tcp-http-ipv4.pcap");
            var total = await Count(src);

            var merged = Path.Combine(dir, "merged.pcapng");
            Assert.Equal(0, (await Run("merge", merged, src, src)).Code);
            Assert.Equal(total * 2, await Count(merged));

            var prefix = Path.Combine(dir, "part");
            Assert.Equal(0, (await Run("split", src, prefix, "--packets", "4")).Code);
            var parts = Directory.GetFiles(dir, "part-*.pcap");
            Assert.Equal((total + 3) / 4, parts.Length);
            Assert.Equal(total, (await Task.WhenAll(parts.Select(Count))).Sum());

            var shifted = Path.Combine(dir, "shifted.pcap");
            Assert.Equal(0, (await Run("shift", src, shifted, "--by", "3600")).Code);
            Assert.Equal(total, await Count(shifted));

            Assert.Equal(1, (await Run("shift", src, shifted)).Code);
            Assert.Equal(1, (await Run("split", src, prefix)).Code);

            var converted = Path.Combine(dir, "c.pcapng");
            Assert.Equal(0, (await Run("convert", src, converted)).Code);
            Assert.Equal(total, await Count(converted));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class CaptureEditorTests
{
    private static RawPacket P(int second) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(second), PackWhisper.Core.Packets.LinkType.Ethernet, [1, 2, 3], 3);

    [Fact]
    public void Merge_orders_by_time_and_concatenate_keeps_file_order()
    {
        var a = new List<RawPacket> { P(1), P(5) };
        var b = new List<RawPacket> { P(2), P(3) };
        Assert.Equal([1, 2, 3, 5], PackWhisper.Capture.Files.CaptureEditor.Merge([a, b]).Select(p => (int)p.Timestamp.ToUnixTimeSeconds()));
        Assert.Equal([1, 5, 2, 3], PackWhisper.Capture.Files.CaptureEditor.Concatenate([a, b]).Select(p => (int)p.Timestamp.ToUnixTimeSeconds()));
    }

    [Fact]
    public void Split_by_duration_starts_a_new_part_after_the_given_time()
    {
        var parts = PackWhisper.Capture.Files.CaptureEditor.SplitByDuration([P(0), P(1), P(10), P(11), P(25)], 10);
        Assert.Equal([2, 2, 1], parts.Select(x => x.Count));
    }

    [Fact]
    public void Trim_and_shift_work_on_time()
    {
        var all = new List<RawPacket> { P(0), P(10), P(20) };
        Assert.Single(PackWhisper.Capture.Files.CaptureEditor.Trim(all, UnixTime(5), UnixTime(15)));
        Assert.Equal(-5, PackWhisper.Capture.Files.CaptureEditor.Shift(all, TimeSpan.FromSeconds(-5))[0].Timestamp.ToUnixTimeSeconds());
    }

    private static DateTimeOffset UnixTime(int s) => DateTimeOffset.UnixEpoch.AddSeconds(s);
}

public class CliExportTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    [Fact]
    public async Task Read_can_print_json_and_csv_with_extra_fields()
    {
        var o = new StringWriter();
        Assert.Equal(0, await new CliApp(o, new StringWriter(), true).RunAsync(["read", Fixture("tcp-http-ipv4.pcap"), "--json", "--fields", "ip.ttl"]));
        using var doc = System.Text.Json.JsonDocument.Parse(o.ToString());
        var first = doc.RootElement[0];
        Assert.Equal("1", first.GetProperty("number").GetString());
        Assert.True(first.TryGetProperty("ip.ttl", out _));

        var csv = new StringWriter();
        Assert.Equal(0, await new CliApp(csv, new StringWriter(), true).RunAsync(["read", Fixture("tcp-http-ipv4.pcap"), "--csv"]));
        Assert.StartsWith("number,time,source,destination,protocol,length,info", csv.ToString());
    }
}

public class CliStdinTests
{
    [Fact]
    public async Task Read_dash_reads_a_capture_stream_from_standard_input()
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "tcp-http-ipv4.pcap"));
        var o = new StringWriter();
        var code = await new CliApp(o, new StringWriter(), true, () => new MemoryStream(bytes)).RunAsync(["read", "-"]);
        Assert.Equal(0, code);
        Assert.Contains("HTTP", o.ToString());
    }
}

public class RingFileWriterTests
{
    private static RawPacket P(int second) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(second), PackWhisper.Core.Packets.LinkType.Ethernet, [1, 2, 3, 4], 4);

    [Fact]
    public void Keeps_only_the_newest_files()
    {
        var dir = Directory.CreateTempSubdirectory("pwring").FullName;
        try
        {
            var ring = new PackWhisper.Capture.Files.RingFileWriter(Path.Combine(dir, "cap"), ".pcapng", keepFiles: 2, packetsPerFile: 3, secondsPerFile: double.PositiveInfinity);
            for (var i = 0; i < 10; i++) ring.Add(P(i));
            ring.Flush();
            Assert.Equal(10, ring.TotalPackets);
            var files = Directory.GetFiles(dir).Select(f => Path.GetFileName(f)!).OrderBy(x => x).ToArray();
            Assert.Equal(["cap-003.pcapng", "cap-004.pcapng"], files);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Starts_a_new_file_after_the_given_seconds()
    {
        var dir = Directory.CreateTempSubdirectory("pwring").FullName;
        try
        {
            var ring = new PackWhisper.Capture.Files.RingFileWriter(Path.Combine(dir, "t"), ".pcapng", keepFiles: 10, packetsPerFile: 1000, secondsPerFile: 5);
            foreach (var s in new[] { 0, 1, 6, 7, 20 }) ring.Add(P(s));
            ring.Flush();
            Assert.Equal(3, Directory.GetFiles(dir).Length);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class CliCompletionTests
{
    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await new CliApp(o, e, true).RunAsync(args);
        return (code, o.ToString(), e.ToString());
    }

    [Theory]
    [InlineData("powershell", "Register-ArgumentCompleter")]
    [InlineData("bash", "complete -F _pwhisper pwhisper")]
    [InlineData("zsh", "compdef _pwhisper pwhisper")]
    public async Task Completion_scripts_list_every_command(string shell, string marker)
    {
        var r = await Run("completion", shell);

        Assert.Equal(0, r.Code);
        Assert.Contains(marker, r.Out);
        foreach (var command in CliCompletion.Commands)
            Assert.Contains(command, r.Out);
        Assert.Contains("--ring-files", r.Out);
    }

    [Fact]
    public async Task Unknown_shell_is_a_usage_error()
    {
        var r = await Run("completion", "fish");

        Assert.Equal(1, r.Code);
        Assert.Contains("powershell", r.Err);
    }

    [Fact]
    public async Task Every_completion_command_appears_in_the_help_text()
    {
        var help = (await Run("help")).Out;

        foreach (var command in CliCompletion.Commands.Where(c => c != "help"))
            Assert.Contains(command, help);
    }
}
