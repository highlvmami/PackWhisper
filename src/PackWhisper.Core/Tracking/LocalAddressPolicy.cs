using System.Net;
using System.Net.Sockets;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Tracking;

/// <summary>
/// Decides which addresses belong to "this computer" so events get a direction.
/// Live capture knows the interface addresses; for capture files we fall back to
/// "private and link-local addresses are local" (RFC 1918, RFC 4193, loopback).
/// </summary>
public sealed class LocalAddressPolicy
{
    private readonly HashSet<IPAddress> _known;

    public LocalAddressPolicy(IEnumerable<IPAddress>? interfaceAddresses = null) =>
        _known = interfaceAddresses?.ToHashSet() ?? new HashSet<IPAddress>();

    public bool HasInterfaceAddresses => _known.Count > 0;

    public bool IsLocal(IPAddress address) => _known.Count > 0 ? _known.Contains(address) : IsPrivate(address);

    public TrafficDirection Direction(IPAddress? source, IPAddress? destination)
    {
        if (source is null || destination is null) return TrafficDirection.Unknown;
        var s = IsLocal(source);
        var d = IsLocal(destination);
        return (s, d) switch
        {
            (true, false) => TrafficDirection.Outbound,
            (false, true) => TrafficDirection.Inbound,
            (true, true) => TrafficDirection.Local,
            _ => TrafficDirection.Unknown,
        };
    }

    /// <summary>Private, loopback, link-local or unique-local: never routed on the public internet.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6) return IsPrivate(address.MapToIPv4());
            var b = address.GetAddressBytes();
            return address.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC; // fe80::/10, fc00::/7
        }

        var v4 = address.GetAddressBytes();
        return v4[0] == 10
               || (v4[0] == 172 && v4[1] >= 16 && v4[1] <= 31)
               || (v4[0] == 192 && v4[1] == 168)
               || (v4[0] == 169 && v4[1] == 254)
               || (v4[0] == 100 && v4[1] >= 64 && v4[1] <= 127); // carrier-grade NAT
    }
}
