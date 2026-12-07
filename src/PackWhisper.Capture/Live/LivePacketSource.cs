using System.Runtime.CompilerServices;
using System.Threading.Channels;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sources;
using SharpPcap;
using SharpPcap.LibPcap;

namespace PackWhisper.Capture.Live;

public sealed record LiveCaptureOptions
{
    /// <summary>Max bytes kept per packet. 256 KiB = whole packet even with offloading (GSO).</summary>
    public int SnapLength { get; init; } = 262_144;

    /// <summary>Packets buffered between the driver thread and the decoder before dropping.</summary>
    public int QueueCapacity { get; init; } = 100_000;

    /// <summary>BPF capture filter (A4), e.g. <c>tcp port 443</c>. Null/empty = everything.</summary>
    public string? Filter { get; init; }
}

/// <summary>
/// Live capture through Npcap via SharpPcap (A1).
///
/// Privacy (section 2): the device is opened with <see cref="DeviceModes.None"/>, i.e.
/// promiscuous mode is OFF — the card only hands us frames addressed to this computer
/// (plus broadcast/multicast), never other people's traffic.
/// </summary>
public sealed class LivePacketSource : IPacketSource
{
    private readonly LibPcapLiveDevice _device;
    private readonly LiveCaptureOptions _options;
    private long _queueDrops;
    private int _started;

    internal LivePacketSource(LibPcapLiveDevice device, string displayName, LiveCaptureOptions options)
    {
        _device = device;
        _options = options;
        DisplayName = displayName;
    }

    public PacketSourceKind Kind => PacketSourceKind.Live;
    public string DisplayName { get; }
    public string InterfaceId => _device.Name;

    /// <summary>Capture filter in effect (A4), null when capturing everything.</summary>
    public string? Filter => string.IsNullOrWhiteSpace(_options.Filter) ? null : _options.Filter;
    public bool IsLive => true;
    public SourceProgress? Progress => null;

    /// <summary>Packets dropped because the decoder could not keep up.</summary>
    public long QueueDrops => Interlocked.Read(ref _queueDrops);

    /// <summary>Packets dropped by the driver/kernel (from pcap statistics), if available.</summary>
    public long DriverDrops
    {
        get
        {
            try { return _device.Opened ? _device.Statistics?.DroppedPackets ?? 0 : 0; }
            catch (PcapException) { return 0; }
        }
    }

    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) throw new InvalidOperationException("Source already started.");

        var channel = Channel.CreateBounded<RawPacket>(new BoundedChannelOptions(_options.QueueCapacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.DropWrite,
        });

        void OnPacket(object sender, PacketCapture e)
        {
            // Copy now: the span is only valid inside this callback.
            var raw = e.GetPacket();
            var packet = new RawPacket(new DateTimeOffset(raw.Timeval.Date, TimeSpan.Zero),
                (LinkType)(uint)raw.LinkLayerType, raw.Data, raw.PacketLength, _device.Name);
            if (!channel.Writer.TryWrite(packet)) Interlocked.Increment(ref _queueDrops);
        }

        _device.OnPacketArrival += OnPacket;
        _device.Open(new DeviceConfiguration
        {
            Mode = DeviceModes.None, // promiscuous OFF (privacy rule)
            Snaplen = _options.SnapLength,
            ReadTimeout = 100,
            Immediate = true,
        });
        if (!string.IsNullOrWhiteSpace(_options.Filter))
        {
            // Compiled into a BPF program and run inside the driver (A4); throws PcapException when invalid.
            _device.Filter = _options.Filter;
        }

        _device.StartCapture();
        try
        {
            await foreach (var packet in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return packet;
            }
        }
        finally
        {
            _device.OnPacketArrival -= OnPacket;
            try
            {
                if (_device.Started) _device.StopCapture();
                _device.Close();
            }
            catch (PcapException) { }
            channel.Writer.TryComplete();
        }
    }

    public ValueTask DisposeAsync()
    {
        try { _device.Dispose(); }
        catch (PcapException) { }
        return ValueTask.CompletedTask;
    }
}
