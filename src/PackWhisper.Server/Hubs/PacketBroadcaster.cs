using Microsoft.AspNetCore.SignalR;
using PackWhisper.Plugin.Abstractions;
using PackWhisper.Server.Api;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Hubs;

/// <summary>
/// H1 — pushes packets, NetEvents and changed connections to the UI in 50 ms batches instead
/// of one message per packet, sampling with <see cref="UiThrottle"/> when the rate exceeds
/// what the browser can draw. Messages: "packets", "events", "connections", "status".
/// </summary>
public sealed class PacketBroadcaster(SessionManager sessions, IHubContext<CaptureHub> hub, ILogger<PacketBroadcaster> logger)
    : BackgroundService
{
    public static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(50);
    private int _statusDirty = 1;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        sessions.StatusChanged += () => Interlocked.Exchange(ref _statusDirty, 1);
        var lastStatus = DateTime.MinValue;
        var dirtyConnections = new Dictionary<Guid, HashSet<string>>();
        using var timer = new PeriodicTimer(BatchInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await FlushPacketsAsync(stoppingToken);
                await FlushEventsAsync(dirtyConnections, stoppingToken);
                await FlushConnectionsAsync(dirtyConnections, stoppingToken);

                // Status (counters, progress, memory) twice per second, or immediately on state change.
                if (Interlocked.Exchange(ref _statusDirty, 0) == 1 || DateTime.UtcNow - lastStatus > TimeSpan.FromMilliseconds(500))
                {
                    lastStatus = DateTime.UtcNow;
                    await hub.Clients.All.SendAsync("status", sessions.GetStatus(), stoppingToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Broadcast failed");
            }
        }
    }

    private async Task FlushPacketsAsync(CancellationToken ct)
    {
        // Drain everything that arrived during this tick, grouped by session (a session switch
        // inside a tick must not mix packet numbers of two sessions).
        var bySession = new List<(Guid Id, List<PacketRowDto> Rows)>();
        while (sessions.Outbound.TryRead(out var next))
        {
            if (bySession.Count == 0 || bySession[^1].Id != next.SessionId) bySession.Add((next.SessionId, new List<PacketRowDto>()));
            bySession[^1].Rows.Add(PacketRowDto.From(next.Packet));
        }

        foreach (var (id, rows) in bySession)
        {
            var (kept, skipped) = UiThrottle.Sample(rows, UiThrottle.MaxRowsPerTick, IsImportant);
            await hub.Clients.All.SendAsync("packets", new PacketBatchDto(id, kept, skipped), ct);
        }
    }

    private async Task FlushEventsAsync(Dictionary<Guid, HashSet<string>> dirty, CancellationToken ct)
    {
        var bySession = new List<(Guid Id, List<NetEvent> Events)>();
        while (sessions.OutboundEvents.TryRead(out var next))
        {
            if (bySession.Count == 0 || bySession[^1].Id != next.SessionId) bySession.Add((next.SessionId, new List<NetEvent>()));
            bySession[^1].Events.AddRange(next.Events);
        }

        foreach (var (id, events) in bySession)
        {
            if (!dirty.TryGetValue(id, out var keys)) dirty[id] = keys = new HashSet<string>();
            foreach (var e in events)
            {
                if (e.Connection is { } c) keys.Add(c.ToString());
            }

            var (kept, skipped) = UiThrottle.Sample(events, UiThrottle.MaxEventsPerTick, IsImportant);
            await hub.Clients.All.SendAsync("events", new EventBatchDto(id, kept.Select(EventDto.From).ToArray(), skipped), ct);
        }
    }

    private async Task FlushConnectionsAsync(Dictionary<Guid, HashSet<string>> dirty, CancellationToken ct)
    {
        var current = sessions.Current;
        foreach (var id in dirty.Keys.ToArray())
        {
            if (current?.Id != id || current.Tracker is not { } tracker)
            {
                dirty.Remove(id); // an old session: its connections are gone
                continue;
            }

            var keys = dirty[id];
            if (keys.Count == 0) continue;
            var batch = keys.Take(UiThrottle.MaxConnectionsPerTick).ToArray();
            foreach (var k in batch) keys.Remove(k);
            var dtos = batch.Select(tracker.FindConnection).OfType<PackWhisper.Core.Tracking.Connection>().Select(ConnectionDto.From).ToArray();
            if (dtos.Length > 0) await hub.Clients.All.SendAsync("connections", new ConnectionBatchDto(id, dtos), ct);
        }
    }

    /// <summary>Rows the student should never miss: handshakes, closes, resets and every analysis note.</summary>
    internal static bool IsImportant(PacketRowDto row) =>
        row.Notes is { Count: > 0 }
        || row.Flags?.Any(f => f is "SYN" or "FIN" or "RST") == true
        || row.Proto is not ("TCP" or "UDP" or "IPv4" or "IPv6" or "Ethernet" or "TLS" or "QUIC");

    internal static bool IsImportant(NetEvent e) =>
        e.Kind is not (NetEventKind.TcpAck or NetEventKind.TcpData or NetEventKind.UdpDatagram or NetEventKind.RttSample);
}
