namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// Decodes protocols that live in a TCP byte stream rather than in single packets:
/// a TLS ClientHello can span two segments, an HTTP response spans many (B3, B5).
/// Core reassembles each direction in order and feeds the bytes to a per-connection
/// <see cref="IStreamParser"/> created by the first analyzer that accepts the stream.
/// Analyzers are plugins like dissectors (O1).
/// </summary>
public interface IStreamAnalyzer
{
    DissectorDescriptor Descriptor { get; }

    /// <summary>Looks at the first bytes the client sent (at least one byte) and the server port.</summary>
    bool Accepts(ReadOnlySpan<byte> clientPrefix, int serverPort);

    IStreamParser CreateParser();
}

/// <summary>Per-connection parser; not shared between connections, so it may keep state.</summary>
public interface IStreamParser
{
    /// <summary>Feeds in-order bytes of one direction; returns the messages completed by them.</summary>
    IReadOnlyList<IProtocolMessage> Feed(bool fromClient, ReadOnlySpan<byte> data);

    /// <summary>True when the parser has nothing more to learn (e.g. TLS after both hellos): Core stops buffering.</summary>
    bool Done { get; }
}
