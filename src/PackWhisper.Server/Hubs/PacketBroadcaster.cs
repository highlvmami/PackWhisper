using Microsoft.AspNetCore.SignalR;
using PackWhisper.Server.Api;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Hubs;

/// <summary>
/// Pushes decoded packets to the UI in batches every 50 ms instead of one message per
/// packet, so the browser stays responsive under load. The full H1 throttling with
/// sampling is completed in stage 4; this already caps one batch at 2,000 rows.
/// </summary>
public sealed class PacketBroadcaster(SessionManager sessions, IHubContext<CaptureHub> hub, ILogger<PacketBroadcaster> logger)
    : BackgroundService
{
    public static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(50);
    private const int MaxBatch = 2000;
    private int _statusDirty = 1;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        sessions.StatusChanged += () => Interlocked.Exchange(ref _statusDirty, 1);
        var batch = new List<PacketRowDto>(MaxBatch);
        OutboundPacket? carry = null;
        var lastStatus = DateTime.MinValue;
        using var timer = new PeriodicTimer(BatchInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                // One message per session run: a session switch inside a tick starts a new batch.
                while (true)
                {
                    batch.Clear();
                    Guid? sessionId = null;
                    if (carry is { } first)
                    {
                        sessionId = first.SessionId;
                        batch.Add(PacketRowDto.From(first.Packet));
                        carry = null;
                    }

                    while (batch.Count < MaxBatch && sessions.Outbound.TryRead(out var next))
                    {
                        sessionId ??= next.SessionId;
                        if (next.SessionId != sessionId)
                        {
                            carry = next;
                            break;
                        }

                        batch.Add(PacketRowDto.From(next.Packet));
                    }

                    if (batch.Count == 0) break;
                    await hub.Clients.All.SendAsync("packets", new PacketBatchDto(sessionId!.Value, batch.ToArray()), stoppingToken);
                    if (carry is null) break;
                }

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
}
