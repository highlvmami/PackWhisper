using PackWhisper.Core.Packets;

namespace PackWhisper.Capture.Files;

internal interface ICaptureFileReader
{
    /// <summary>Next packet, or null at the end of the file.</summary>
    ValueTask<RawPacket?> ReadNextAsync(CancellationToken cancellationToken);

    /// <summary>True when the file ended in the middle of a record (e.g. capture was killed).</summary>
    bool Truncated { get; }
}

internal static class StreamExtensions
{
    /// <summary>Reads exactly <paramref name="buffer"/>.Length bytes. Returns the number read (less only at end of stream).</summary>
    public static async ValueTask<int> ReadFullyAsync(this Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], ct).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
        }

        return total;
    }

    /// <summary>Converts "units since the Unix epoch" (units = 1/<paramref name="unitsPerSecond"/> s) to a timestamp.</summary>
    public static DateTimeOffset FromUnixUnits(ulong units, ulong unitsPerSecond)
    {
        var seconds = units / unitsPerSecond;
        var fraction = units % unitsPerSecond;
        var ticks = (long)((UInt128)fraction * TimeSpan.TicksPerSecond / unitsPerSecond);
        try
        {
            return DateTimeOffset.UnixEpoch.AddSeconds(seconds).AddTicks(ticks);
        }
        catch (ArgumentOutOfRangeException)
        {
            return DateTimeOffset.UnixEpoch;
        }
    }
}
