using System.Runtime.CompilerServices;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sources;

namespace PackWhisper.Capture.Files;

/// <summary>
/// Reads a .pcap or .pcapng file (A2) from any stream — a file on disk, or the request
/// body of a drag-and-drop upload (streamed, never stored on disk). The format is
/// detected from the magic number, not from the file extension.
/// </summary>
public sealed class FilePacketSource : IPacketSource
{
    private readonly CountingStream _stream;
    private readonly long? _totalBytes;
    private ICaptureFileReader? _reader;

    /// <param name="stream">Source stream; owned (disposed) by this object.</param>
    /// <param name="displayName">File name shown in the UI.</param>
    /// <param name="totalBytes">Total size for the progress bar, if known.</param>
    public FilePacketSource(Stream stream, string displayName, long? totalBytes = null)
    {
        _stream = new CountingStream(new BufferedStream(stream, 1 << 16));
        DisplayName = displayName;
        _totalBytes = totalBytes ?? (stream.CanSeek ? stream.Length : null);
    }

    public static FilePacketSource Open(string path) =>
        new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true),
            Path.GetFileName(path));

    public PacketSourceKind Kind => PacketSourceKind.File;
    public string DisplayName { get; }
    public bool IsLive => false;
    public SourceProgress? Progress => new(_stream.BytesRead, _totalBytes);

    /// <summary>Format detected after the first read.</summary>
    public CaptureFileFormat Format { get; private set; }

    /// <summary>True if the file ended mid-record (it was probably cut off while being written).</summary>
    public bool Truncated => _reader?.Truncated ?? false;

    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _reader ??= await CreateReaderAsync(cancellationToken).ConfigureAwait(false);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var packet = await _reader.ReadNextAsync(cancellationToken).ConfigureAwait(false);
            if (packet is null) yield break;
            yield return packet;
        }
    }

    private async Task<ICaptureFileReader> CreateReaderAsync(CancellationToken ct)
    {
        var magic = new byte[4];
        var read = await _stream.ReadFullyAsync(magic, ct).ConfigureAwait(false);
        Format = CaptureFileFormatDetector.Detect(magic.AsSpan(0, read));
        var replay = new PrefixStream(magic.AsMemory(0, read), _stream);
        return Format switch
        {
            CaptureFileFormat.Pcap => new PcapReader(replay),
            CaptureFileFormat.PcapNg => new PcapNgReader(replay),
            _ => throw new CaptureFileException(CaptureFileException.UnknownFormat, "The file is neither pcap nor pcapng."),
        };
    }

    public ValueTask DisposeAsync() => _stream.DisposeAsync();

    /// <summary>Counts bytes for the progress bar.</summary>
    private sealed class CountingStream(Stream inner) : Stream
    {
        private long _bytesRead;
        public long BytesRead => Interlocked.Read(ref _bytesRead);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var n = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref _bytesRead, n);
            return n;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            Interlocked.Add(ref _bytesRead, n);
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    /// <summary>Re-serves the already consumed magic bytes before continuing with the inner stream.</summary>
    private sealed class PrefixStream(ReadOnlyMemory<byte> prefix, Stream inner) : Stream
    {
        private ReadOnlyMemory<byte> _prefix = prefix;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_prefix.IsEmpty) return await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            var n = Math.Min(buffer.Length, _prefix.Length);
            _prefix[..n].CopyTo(buffer);
            _prefix = _prefix[n..];
            return n;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
