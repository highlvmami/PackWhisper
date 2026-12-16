using System.Diagnostics;
using System.Net;
using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Capture.Processes;

/// <summary>A running application with the local ports it currently uses.</summary>
public sealed record AppSockets(string Name, IReadOnlyList<int> ProcessIds, IReadOnlyList<int> TcpPorts, IReadOnlyList<int> UdpPorts, string? Ancestors = null);

/// <summary>
/// Maps local sockets to processes (A5) by polling the operating system's socket tables.
///
/// Why polling: Windows has no cheap "who owns this packet" API. The IP Helper tables list
/// every open socket with its owning process id, so we read them periodically and when a
/// lookup misses. A connection that opens and closes between two reads can't be matched;
/// those are shown as "Unknown" (documented limitation, section 16).
/// </summary>
public sealed class ProcessMap : IProcessResolver, IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MissRefreshGap = TimeSpan.FromMilliseconds(200);

    private readonly Func<IReadOnlyList<SocketOwner>> _readTable;
    private readonly Func<int, (string Name, string? Path)?> _describe;
    private readonly Func<IReadOnlyDictionary<int, int>> _readParents;
    private readonly Dictionary<int, (string Name, string? Path)?> _processes = new();
    private readonly object _refreshGate = new();
    private readonly Timer? _timer;
    private volatile Dictionary<(string Transport, int Port), SocketOwner[]> _table = new();
    private DateTime _lastRefresh = DateTime.MinValue;
    private int _missPending;

    /// <param name="readTable">Reads the socket table; defaults to the Windows IP Helper API.</param>
    /// <param name="describe">Name and executable path of a process id.</param>
    /// <param name="autoRefresh">Poll in the background (live capture); false for tests.</param>
    public ProcessMap(Func<IReadOnlyList<SocketOwner>>? readTable = null, Func<int, (string, string?)?>? describe = null, bool autoRefresh = true,
        Func<IReadOnlyDictionary<int, int>>? readParents = null)
    {
        _readParents = readParents ?? ParentProcesses.Snapshot;
        _readTable = readTable ?? DefaultReader;
        _describe = describe ?? DescribeProcess;
        Refresh();
        if (autoRefresh) _timer = new Timer(_ => SafeRefresh(), null, RefreshInterval, RefreshInterval);
    }

    /// <summary>True when the platform can map sockets to processes at all (Windows).</summary>
    public static bool IsSupported => OperatingSystem.IsWindows();

    public ProcessRef? Resolve(string transport, IPEndPoint local)
    {
        var hit = Find(_table, transport, local);
        if (hit is null)
        {
            RequestRefreshAfterMiss();
            return null;
        }

        var info = Describe(hit.Value.ProcessId);
        return info is null ? null : new ProcessRef(hit.Value.ProcessId, info.Value.Name);
    }

    /// <summary>Executable path of a process seen in the table (for its icon), if known.</summary>
    public string? PathOf(int processId)
    {
        lock (_processes) return _processes.GetValueOrDefault(processId)?.Path;
    }

    /// <summary>Applications with open sockets right now, for "only this app" capture filters (A4).</summary>
    public IReadOnlyList<AppSockets> Applications()
    {
        SafeRefresh();
        IReadOnlyDictionary<int, int> parents;
        try { parents = _readParents(); } catch (Exception ex) when (ex is not OutOfMemoryException) { parents = new Dictionary<int, int>(); }
        return _table.Values.SelectMany(x => x)
            .Select(s => (Socket: s, Info: Describe(s.ProcessId)))
            .Where(x => x.Info is not null && x.Socket.ProcessId > 4)
            .GroupBy(x => x.Info!.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AppSockets(g.Key,
                g.Select(x => x.Socket.ProcessId).Distinct().Order().ToArray(),
                g.Where(x => x.Socket.Transport == ProtocolIds.Tcp).Select(x => x.Socket.LocalPort).Distinct().Order().ToArray(),
                g.Where(x => x.Socket.Transport == ProtocolIds.Udp).Select(x => x.Socket.LocalPort).Distinct().Order().ToArray(),
                g.Select(x => ParentProcesses.Chain(x.Socket.ProcessId, parents, pid => Describe(pid)?.Name)).FirstOrDefault(c => c is not null)))
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static SocketOwner? Find(Dictionary<(string, int), SocketOwner[]> table, string transport, IPEndPoint local)
    {
        if (!table.TryGetValue((transport, local.Port), out var candidates)) return null;
        SocketOwner? wildcard = null;
        foreach (var c in candidates)
        {
            if (c.LocalAddress.Equals(local.Address)) return c;
            if (IsWildcard(c.LocalAddress, local.Address)) wildcard ??= c;
        }

        // Unbound (0.0.0.0 / ::) sockets accept traffic for any local address.
        return wildcard ?? (candidates.Length == 1 ? candidates[0] : null);
    }

    private static bool IsWildcard(IPAddress socket, IPAddress packet) =>
        socket.Equals(IPAddress.Any) || socket.Equals(IPAddress.IPv6Any)
        || (packet.IsIPv4MappedToIPv6 && socket.Equals(packet.MapToIPv4()));

    public void Refresh()
    {
        IReadOnlyList<SocketOwner> rows;
        try { rows = _readTable(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return; }

        var table = rows.GroupBy(r => (r.Transport, r.LocalPort)).ToDictionary(g => g.Key, g => g.ToArray());
        _table = table;
        lock (_refreshGate) _lastRefresh = DateTime.UtcNow;

        // Forget processes that no longer own sockets (pid reuse).
        var live = rows.Select(r => r.ProcessId).ToHashSet();
        lock (_processes)
        {
            foreach (var pid in _processes.Keys.Where(p => !live.Contains(p)).ToArray()) _processes.Remove(pid);
        }
    }

    private void SafeRefresh()
    {
        try { Refresh(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    private void RequestRefreshAfterMiss()
    {
        lock (_refreshGate)
        {
            if (DateTime.UtcNow - _lastRefresh < MissRefreshGap) return;
        }

        if (Interlocked.Exchange(ref _missPending, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            SafeRefresh();
            Interlocked.Exchange(ref _missPending, 0);
        });
    }

    private (string Name, string? Path)? Describe(int pid)
    {
        lock (_processes)
        {
            if (_processes.TryGetValue(pid, out var known)) return known;
        }

        var info = pid switch
        {
            0 => ("System Idle Process", null),
            4 => ("System", null),
            _ => _describe(pid),
        };
        lock (_processes) _processes[pid] = info;
        return info;
    }

    private static (string, string?)? DescribeProcess(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            string? path = null;
            try { path = p.MainModule?.FileName; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            return (p.ProcessName, path);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // already exited
        }
    }

    private static IReadOnlyList<SocketOwner> DefaultReader() =>
        OperatingSystem.IsWindows() ? WindowsSocketTables.ReadAll() : Array.Empty<SocketOwner>();

    public void Dispose() => _timer?.Dispose();
}
