namespace PackWhisper.Plugin.Abstractions;

/// <summary>
/// TCP connection states (RFC 793 figure 6, Kurose &amp; Ross figure 3.41/3.42).
/// PackWhisper only observes packets, so each endpoint's state is inferred from what it sent and received.
/// </summary>
public enum TcpState
{
    Closed,
    Listen,
    SynSent,
    SynReceived,
    Established,
    FinWait1,
    FinWait2,
    CloseWait,
    Closing,
    LastAck,
    TimeWait,
}
