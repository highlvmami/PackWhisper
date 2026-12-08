using System.Net;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <summary>
/// Immutable view of a session that the analyses (F, N and the statistics of P6-P8) work on.
/// Analyses are pure functions of this input, so they are easy to test and never touch payloads
/// beyond what the screen shows (H3).
/// </summary>
public sealed class AnalysisInput
{
    public required IReadOnlyList<Connection> Connections { get; init; }
    public required IReadOnlyList<NetEvent> Events { get; init; }
    public IReadOnlyList<PacketInfo> Packets { get; init; } = [];
    /// <summary>Country code of a public address, or null (C5/J6 offline database).</summary>
    public Func<IPAddress, string?> CountryOf { get; init; } = _ => null;
    public Func<IPAddress, string?> NameOf { get; init; } = _ => null;

    private ILookup<string, NetEvent>? _byConnection;

    public ILookup<string, NetEvent> EventsByConnection =>
        _byConnection ??= Events.Where(e => e.Connection is not null).ToLookup(e => e.Connection!.ToString());

    /// <summary>The end of a connection that is this computer (the private one; the client when both or neither are).</summary>
    public static bool ClientIsLocal(Connection c) =>
        LocalAddressPolicy.IsPrivate(c.Client.Address) || !LocalAddressPolicy.IsPrivate(c.Server.Address);

    public static long BytesSent(Connection c) => ClientIsLocal(c) ? c.BytesFromClient : c.BytesFromServer;
    public static long BytesReceived(Connection c) => ClientIsLocal(c) ? c.BytesFromServer : c.BytesFromClient;

    public static IPAddress RemoteAddress(Connection c) => ClientIsLocal(c) ? c.Server.Address : c.Client.Address;
    public static int RemotePort(Connection c) => ClientIsLocal(c) ? c.Server.Port : c.Client.Port;

    public string Host(Connection c) => c.TlsServerName ?? c.Domain ?? NameOf(RemoteAddress(c)) ?? RemoteAddress(c).ToString();

    public static string AppName(Connection c) => c.Process?.Name ?? "";

    /// <summary>"a.cdn.example.com" → "example.com" (last two labels); addresses are left alone.</summary>
    public static string BaseDomain(string host)
    {
        if (IPAddress.TryParse(host, out _)) return host;
        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 2 ? host : string.Join('.', parts[^2..]);
    }
}
