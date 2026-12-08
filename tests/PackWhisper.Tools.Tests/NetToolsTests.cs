using System.Net;
using PackWhisper.Tools.Net;
using Xunit;

namespace PackWhisper.Tools.Tests;

public class SubnetCalculatorTests
{
    [Fact]
    public void Slash24()
    {
        var s = SubnetCalculator.Parse("192.168.1.77/24")!;
        Assert.Equal("192.168.1.0", s.Network);
        Assert.Equal("192.168.1.255", s.Broadcast);
        Assert.Equal("255.255.255.0", s.Netmask);
        Assert.Equal("0.0.0.255", s.Wildcard);
        Assert.Equal("192.168.1.1", s.FirstUsable);
        Assert.Equal("192.168.1.254", s.LastUsable);
        Assert.Equal("254", s.UsableHosts.ToString());
    }

    [Fact]
    public void MaskForms()
    {
        Assert.Equal(26, SubnetCalculator.Parse("10.0.0.5/255.255.255.192")!.Prefix);
        Assert.Equal(26, SubnetCalculator.Parse("10.0.0.5 255.255.255.192")!.Prefix);
        Assert.Null(SubnetCalculator.Parse("not an ip"));
    }

    [Fact]
    public void PointToPoint()
    {
        Assert.Equal("2", SubnetCalculator.Parse("10.0.0.0/31")!.UsableHosts.ToString());
        Assert.Equal("1", SubnetCalculator.Parse("10.0.0.1/32")!.UsableHosts.ToString());
    }

    [Fact]
    public void DivideInFour()
    {
        var net = SubnetCalculator.Parse("192.168.0.0/24")!;
        var split = SubnetCalculator.Divide(net, 26);
        Assert.Null(split.Error);
        Assert.Equal(4, split.Parts.Count);
        Assert.Equal("192.168.0.192", split.Parts[3].Subnet.Network);
    }

    [Fact]
    public void DivideRefusesTooMany()
    {
        var net = SubnetCalculator.Parse("10.0.0.0/8")!;
        Assert.NotNull(SubnetCalculator.Divide(net, 24).Error);
    }

    [Fact]
    public void VlsmLargestFirst()
    {
        var net = SubnetCalculator.Parse("192.168.10.0/24")!;
        var r = SubnetCalculator.Vlsm(net, new List<(string, int)> { ("A", 10), ("B", 100), ("C", 50) });
        Assert.Null(r.Error);
        Assert.Equal("192.168.10.0", r.Parts.First(p => p.Name == "B").Subnet.Network);
        Assert.Equal(25, r.Parts.First(p => p.Name == "B").Subnet.Prefix);
        Assert.Equal(26, r.Parts.First(p => p.Name == "C").Subnet.Prefix);
    }

    [Fact]
    public void VlsmNoRoom()
    {
        var net = SubnetCalculator.Parse("192.168.10.0/28")!;
        var r = SubnetCalculator.Vlsm(net, new List<(string, int)> { ("A", 100) });
        Assert.NotNull(r.Error);
    }

    [Fact]
    public void Ipv6()
    {
        var s = SubnetCalculator.Parse("2001:db8::1/64")!;
        Assert.Equal("6", s.Version);
        Assert.Equal(64, s.Prefix);
    }
}

public class IpInfoTests
{
    [Theory]
    [InlineData("10.1.2.3", "private")]
    [InlineData("127.0.0.1", "loopback")]
    [InlineData("169.254.1.1", "linkLocal")]
    [InlineData("100.64.0.1", "sharedSpace")]
    [InlineData("224.0.0.1", "multicast")]
    [InlineData("8.8.8.8", "public")]
    [InlineData("fc00::1", "uniqueLocal")]
    public void Classifies(string ip, string kind) =>
        Assert.Equal(kind, IpInfo.Classify(IPAddress.Parse(ip)));

    [Fact]
    public void DescribeRejectsGarbage() => Assert.Null(IpInfo.Describe("hello", null));

    [Fact]
    public void DescribePrivateHasNoCountry()
    {
        var r = IpInfo.Describe("192.168.0.1", null)!;
        Assert.False(r.IsPublic);
        Assert.Null(r.Country);
    }
}
