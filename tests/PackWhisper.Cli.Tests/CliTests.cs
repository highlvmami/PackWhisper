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
