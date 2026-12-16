using System.Net;
using PackWhisper.Capture.Processes;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Capture.Tests;

public class ProcessTreeTests
{
    private static readonly Dictionary<int, int> Parents = new() { [100] = 50, [50] = 20, [20] = 4, [300] = 300 };
    private static string? Name(int pid) => $"p{pid}.exe";

    [Fact]
    public void Chain_lists_ancestors_and_stops_at_system_processes()
    {
        Assert.Equal("p50.exe ← p20.exe", ParentProcesses.Chain(100, Parents, Name));
        Assert.Null(ParentProcesses.Chain(20, Parents, Name));
        Assert.Null(ParentProcesses.Chain(999, Parents, Name));
    }

    [Fact]
    public void Chain_survives_loops_and_respects_the_depth()
    {
        Assert.Null(ParentProcesses.Chain(300, Parents, Name));
        Assert.Equal("p50.exe", ParentProcesses.Chain(100, Parents, Name, depth: 1));
    }

    [Fact]
    public void Applications_carry_the_ancestor_chain()
    {
        var rows = new List<SocketOwner> { new(ProtocolIds.Tcp, IPAddress.Any, 443, 100) };
        using var map = new ProcessMap(() => rows, pid => ($"p{pid}.exe", null), autoRefresh: false, readParents: () => Parents);

        Assert.Equal("p50.exe ← p20.exe", map.Applications().Single().Ancestors);
    }
}
