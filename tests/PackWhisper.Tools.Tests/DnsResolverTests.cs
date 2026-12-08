using System.Net;
using System.Text;
using PackWhisper.Tools.Net;
using Xunit;

namespace PackWhisper.Tools.Tests;

public class DnsResolverTests
{
    private static void Name(MemoryStream ms, string n)
    {
        foreach (var l in n.Split('.', StringSplitOptions.RemoveEmptyEntries)) { ms.WriteByte((byte)l.Length); ms.Write(Encoding.ASCII.GetBytes(l)); }
        ms.WriteByte(0);
    }

    private static void Rec(MemoryStream ms, string name, int type, byte[] data)
    {
        Name(ms, name);
        ms.Write(new byte[] { 0, (byte)type, 0, 1, 0, 0, 1, 0, (byte)(data.Length >> 8), (byte)data.Length });
        ms.Write(data);
    }

    private static byte[] NameBytes(string n) { var m = new MemoryStream(); Name(m, n); return m.ToArray(); }

    /// <summary>Builds a response echoing the query id. Authority NS plus glue, or a final answer.</summary>
    private static byte[] Response(byte[] query, string qname, int rcode, (string zone, string ns, string glue)? referral, string? answerIp, bool tc = false)
    {
        var ms = new MemoryStream();
        var flags = 0x8000 | (tc ? 0x200 : 0) | rcode;
        var an = answerIp != null ? 1 : 0;
        var ns = referral.HasValue ? 1 : 0;
        ms.Write(new byte[] { query[0], query[1], (byte)(flags >> 8), (byte)flags, 0, 1, 0, (byte)an, 0, (byte)ns, 0, (byte)ns });
        Name(ms, qname);
        ms.Write(new byte[] { 0, 1, 0, 1 });
        if (answerIp != null) Rec(ms, qname, 1, IPAddress.Parse(answerIp).GetAddressBytes());
        if (referral is { } r)
        {
            Rec(ms, r.zone, 2, NameBytes(r.ns));
            Rec(ms, r.ns, 1, IPAddress.Parse(r.glue).GetAddressBytes());
        }
        return ms.ToArray();
    }

    private sealed class Fake(Func<IPAddress, byte[], bool, byte[]?> f) : IDnsTransport
    {
        public int Calls;
        public Task<byte[]?> QueryAsync(IPAddress s, byte[] q, bool tcp, int t, CancellationToken ct) { Calls++; return Task.FromResult(f(s, q, tcp)); }
    }

    private static readonly IReadOnlyList<(string, IPAddress)> Roots = new List<(string, IPAddress)> { ("root.test", IPAddress.Parse("198.51.100.1")) };

    [Fact]
    public async Task FollowsReferralsToAnswer()
    {
        var t = new Fake((s, q, _) => s.ToString() switch
        {
            "198.51.100.1" => Response(q, "www.example.com", 0, ("com", "ns.com", "198.51.100.2"), null),
            "198.51.100.2" => Response(q, "www.example.com", 0, ("example.com", "ns.example.com", "198.51.100.3"), null),
            _ => Response(q, "www.example.com", 0, null, "203.0.113.7"),
        });
        var r = await new DnsResolver(t, Roots).ResolveAsync("www.example.com", "A", CancellationToken.None);
        Assert.Equal("answer", r.Result);
        Assert.Equal(new[] { "referral", "referral", "answer" }, r.Steps.Select(x => x.Outcome));
        Assert.Equal("203.0.113.7", r.Final[0].Data);
    }

    [Fact]
    public async Task RefusesPrivateGlue()
    {
        var t = new Fake((s, q, _) => Response(q, "evil.test", 0, ("evil.test", "ns.evil.test", "192.168.1.1"), null));
        var r = await new DnsResolver(t, Roots).ResolveAsync("evil.test", "A", CancellationToken.None);
        Assert.Equal("error", r.Result);
        Assert.Equal(1, t.Calls);
    }

    [Fact]
    public async Task NxdomainStops()
    {
        var t = new Fake((s, q, _) => Response(q, "nope.test", 3, null, null));
        var r = await new DnsResolver(t, Roots).ResolveAsync("nope.test", "A", CancellationToken.None);
        Assert.Equal("nxdomain", r.Result);
    }

    [Fact]
    public async Task TimeoutEndsWithoutLooping()
    {
        var t = new Fake((_, _, _) => null);
        var r = await new DnsResolver(t, Roots).ResolveAsync("x.test", "A", CancellationToken.None);
        Assert.Equal("error", r.Result);
        Assert.True(t.Calls <= DnsResolver.MaxQueries);
    }

    [Fact]
    public async Task TruncatedFallsBackToTcp()
    {
        var t = new Fake((s, q, tcp) => tcp ? Response(q, "big.test", 0, null, "203.0.113.9") : Response(q, "big.test", 0, null, null, tc: true));
        var r = await new DnsResolver(t, Roots).ResolveAsync("big.test", "A", CancellationToken.None);
        Assert.Equal("answer", r.Result);
        Assert.Equal("truncated", r.Steps[0].Outcome);
    }

    [Fact]
    public async Task BadInputIsRejected()
    {
        var r = await new DnsResolver(new Fake((_, _, _) => null), Roots).ResolveAsync("", "A", CancellationToken.None);
        Assert.Equal("error", r.Result);
        r = await new DnsResolver(new Fake((_, _, _) => null), Roots).ResolveAsync("a.test", "XYZ", CancellationToken.None);
        Assert.Equal("error", r.Result);
    }

    [Fact]
    public void WireParsesCompressedName()
    {
        // header + question a.b + answer with pointer to offset 12
        var q = DnsWire.BuildQuery(7, "a.b", "A");
        var resp = new List<byte>(q) { };
        resp[2] = 0x80; resp[7] = 1;
        resp.AddRange(new byte[] { 0xc0, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 1, 2, 3, 4 });
        var m = DnsWire.Parse(resp.ToArray())!;
        Assert.Equal("a.b", m.Answers[0].Name);
        Assert.Equal("1.2.3.4", m.Answers[0].Data);
        Assert.Null(DnsWire.Parse(new byte[] { 1, 2, 3 }));
    }
}
