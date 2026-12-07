namespace PackWhisper.Core.Packets;

/// <summary>What connection tracking learned about one packet.</summary>
public sealed class PacketAnalysis
{
    /// <summary>
    /// Analysis note keys, e.g. <c>tcp.retransmission</c> or <c>tcp.dupAck#2</c> (count after '#').
    /// The UI translates them (i18n <c>analysis.*</c>); <see cref="English"/> is used for the CLI and logs.
    /// </summary>
    public List<string> Notes { get; } = new();

    public static string English(string note)
    {
        var hash = note.IndexOf('#');
        var key = hash < 0 ? note : note[..hash];
        var text = key switch
        {
            "tcp.retransmission" => "TCP Retransmission",
            "tcp.fastRetransmission" => "TCP Fast Retransmission",
            "tcp.outOfOrder" => "TCP Out-Of-Order",
            "tcp.lostSegment" => "TCP Previous segment not captured",
            "tcp.dupAck" => "TCP Dup ACK",
            "tcp.zeroWindow" => "TCP ZeroWindow",
            "tcp.windowUpdate" => "TCP Window Update",
            "tcp.keepAlive" => "TCP Keep-Alive",
            _ => key,
        };
        return hash < 0 ? text : $"{text} #{note[(hash + 1)..]}";
    }
    public long? RelativeSeq { get; set; }
    public long? RelativeAck { get; set; }
    /// <summary>TCP one-liner with relative numbers: <c>52344 → 443 [ACK] Seq=1 Ack=1 Win=… Len=0</c>.</summary>
    public string? TcpSummary { get; set; }
    public string? ConnectionKey { get; set; }
    /// <summary>Domain of the remote side, from DNS answers or TLS SNI.</summary>
    public string? Domain { get; set; }
}
