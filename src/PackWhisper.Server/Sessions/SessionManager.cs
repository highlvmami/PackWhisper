using System.Threading.Channels;
using PackWhisper.Capture.Files;
using PackWhisper.Capture.Live;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Sources;
using PackWhisper.Core.Tracking;
using PackWhisper.Core.Plugins;
using PackWhisper.Server.Api;

namespace PackWhisper.Server.Sessions;

/// <summary>
/// Owns the current <see cref="CaptureSession"/> (one at a time in stage 1; comparing two
/// sessions, N1, comes later). Decoded packets are queued for the UI broadcaster.
/// </summary>
public sealed class SessionManager : IAsyncDisposable
{
    private readonly DissectionPipeline _pipeline;
    private readonly LiveCaptureService _live;
    private readonly ILogger<SessionManager> _logger;
    private readonly SemaphoreSlim _switchLock = new(1, 1);
    private readonly Channel<OutboundPacket> _outbound = Channel.CreateBounded<OutboundPacket>(
        new BoundedChannelOptions(200_000) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Channel<OutboundEvents> _outboundEvents = Channel.CreateBounded<OutboundEvents>(
        new BoundedChannelOptions(50_000) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private CaptureSession? _current;
    private RateMeter _rate = new();

    private readonly PluginCatalog _catalog;

    public SessionManager(DissectionPipeline pipeline, LiveCaptureService live, PluginCatalog catalog, ILogger<SessionManager> logger)
    {
        _pipeline = pipeline;
        _live = live;
        _catalog = catalog;
        _logger = logger;
    }

    public CaptureSession? Current => _current;

    /// <summary>Packets waiting to be pushed to the UI.</summary>
    public ChannelReader<OutboundPacket> Outbound => _outbound.Reader;

    /// <summary>NetEvents waiting to be pushed to the UI (H1 batches them with the packets).</summary>
    public ChannelReader<OutboundEvents> OutboundEvents => _outboundEvents.Reader;

    public event Action? StatusChanged;

    public async Task<CaptureSession> StartLiveAsync(string interfaceId)
    {
        var source = _live.CreateSource(interfaceId);
        _logger.LogInformation("Starting live capture on {Interface}", source.DisplayName);
        // Directions (inbound/outbound) come from this interface's own addresses.
        var addresses = _live.ListInterfaces().FirstOrDefault(i => i.Id == interfaceId)?.Addresses
            .Select(a => System.Net.IPAddress.TryParse(a.Split('%')[0], out var ip) ? ip : null)
            .OfType<System.Net.IPAddress>()
            .ToArray();
        return await StartAsync(source, new LocalAddressPolicy(addresses));
    }

    /// <summary>Opens a capture file from a stream and waits until it is fully read (or cancelled).</summary>
    public async Task<CaptureSession> OpenFileAsync(Stream stream, string fileName, long? length, CancellationToken cancellationToken)
    {
        var source = new FilePacketSource(stream, fileName, length);
        _logger.LogInformation("Opening capture file ({Bytes} bytes)", length);
        var session = await StartAsync(source);
        using (cancellationToken.Register(() => _ = session.StopAsync()))
        {
            await session.Completion;
        }

        return session;
    }

    public async Task<CaptureSession> StartAsync(IPacketSource source, LocalAddressPolicy? local = null)
    {
        await _switchLock.WaitAsync();
        try
        {
            if (_current is not null)
            {
                await _current.DisposeAsync();
            }

            var session = new CaptureSession(source, _pipeline,
                id => new NetEventEngine(id, local ?? new LocalAddressPolicy(), _catalog.EnabledStreamAnalyzers));
            session.PacketDecoded += (s, packet) => _outbound.Writer.TryWrite(new OutboundPacket(s.Id, packet));
            session.EventsProduced += (s, events) => _outboundEvents.Writer.TryWrite(new OutboundEvents(s.Id, events));
            session.StateChanged += (s, state) =>
            {
                if (state == SessionState.Failed)
                {
                    _logger.LogWarning(s.Error, "Session {Session} failed", s.Id);
                }
                else
                {
                    _logger.LogInformation("Session {Session} is now {State}", s.Id, state);
                }

                StatusChanged?.Invoke();
            };
            _current = session;
            _rate = new RateMeter();
            session.Start();
            return session;
        }
        finally
        {
            _switchLock.Release();
        }
    }

    public void Pause() => _current?.Pause();

    public void Resume() => _current?.Resume();

    public async Task StopAsync()
    {
        if (_current is { } session) await session.StopAsync();
    }

    public SessionStatusDto GetStatus()
    {
        var memory = GC.GetTotalMemory(forceFullCollection: false);
        var session = _current;
        if (session is null) return SessionStatusDto.Idle(memory);

        var packets = session.Packets.Count;
        var dropped = session.DroppedWhilePaused;
        if (session.Source is LivePacketSource live) dropped += live.QueueDrops + live.DriverDrops;

        (string? code, string? detail) = session.Error switch
        {
            null => (null, null),
            CaptureFileException cfe => (cfe.Code, cfe.Message),
            _ => ("errors.session.failed", session.Error.Message),
        };

        return new SessionStatusDto(
            session.Id,
            session.State.ToString().ToLowerInvariant(),
            session.Source.Kind.ToString().ToLowerInvariant(),
            session.Source.DisplayName,
            packets,
            session.Packets.CapturedBytes,
            _rate.Sample(packets),
            session.Source.Progress?.Fraction,
            dropped,
            memory,
            code,
            detail,
            session.Source is FilePacketSource { Truncated: true },
            session.Events.Count,
            session.Tracker?.Connections.Count ?? 0);
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return; // also disposed by the DI container
        if (_current is not null) await _current.DisposeAsync();
        _switchLock.Dispose();
    }

    /// <summary>Packets per second over the last sampling interval.</summary>
    private sealed class RateMeter
    {
        private long _lastCount;
        private DateTime _lastTime = DateTime.UtcNow;
        private double _rate;

        public double Sample(long count)
        {
            lock (this)
            {
                var now = DateTime.UtcNow;
                var elapsed = (now - _lastTime).TotalSeconds;
                if (elapsed >= 0.5)
                {
                    _rate = (count - _lastCount) / elapsed;
                    _lastCount = count;
                    _lastTime = now;
                }

                return Math.Max(0, _rate);
            }
        }
    }
}

/// <summary>A decoded packet tagged with its session, so the UI never mixes two sessions.</summary>
public readonly record struct OutboundPacket(Guid SessionId, PacketInfo Packet);

/// <summary>NetEvents of one packet, tagged with their session.</summary>
public sealed record OutboundEvents(Guid SessionId, IReadOnlyList<PackWhisper.Plugin.Abstractions.NetEvent> Events);
