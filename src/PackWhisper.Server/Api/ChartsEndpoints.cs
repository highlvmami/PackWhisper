using System.Globalization;
using System.Net;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Tracking;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;
using PackWhisper.Tools.Geo;

namespace PackWhisper.Server.Api;

/// <summary>Offline IP→country database, loaded once from the geoip component (C5, J6).</summary>
public sealed class GeoService(ServerOptions options)
{
    private readonly Lazy<GeoIpDatabase?> _database = new(() => GeoIpDatabase.TryLoadFromContent(options.ContentRoot));

    public GeoIpDatabase? Database => _database.Value;
}

/// <summary>Stage 7: data for the charts (C4, C7) and the world map (C5).</summary>
public static class ChartsEndpoints
{
    /// <summary>Bucket widths the throughput chart can use (ms), so the axis stays readable.</summary>
    private static readonly long[] BucketSteps = [100, 250, 500, 1_000, 2_000, 5_000, 10_000, 30_000, 60_000, 300_000, 600_000, 1_800_000, 3_600_000];

    public static void MapChartsApi(this RouteGroupBuilder api)
    {
        // C4: bytes per time bucket, outbound/inbound and per application.
        api.MapGet("/charts/throughput", (SessionManager s, string? connection, string? app, int? buckets) =>
            Results.Ok(Throughput(s, connection, app, Math.Clamp(buckets ?? 240, 20, 600))));

        // C7: protocol distribution by packets and bytes.
        api.MapGet("/charts/protocols", (SessionManager s, string? connection) =>
        {
            var packets = s.Current?.Packets.Snapshot() ?? [];
            var rows = packets
                .Where(p => connection is null || p.Analysis.ConnectionKey == connection)
                .GroupBy(p => p.Protocol)
                .Select(g => new ProtocolShareDto(g.Key, g.LongCount(), g.Sum(p => (long)p.Raw.OriginalLength)))
                .OrderByDescending(r => r.Bytes)
                .ToArray();
            return Results.Ok(rows);
        });

        api.MapGet("/geo/status", (GeoService geo) => Results.Ok(new GeoStatusDto(geo.Database is not null, GeoIpDatabase.Attribution, geo.Database?.RangeCount ?? 0)));

        // C5: who is this computer talking to, by country.
        api.MapGet("/geo/map", (SessionManager s, GeoService geo) => Results.Ok(GeoMap(s, geo.Database)));

        api.MapGet("/geo/lookup", (string ip, GeoService geo) =>
            IPAddress.TryParse(ip, out var address)
                ? Results.Ok(new { ip = address.ToString(), isPrivate = LocalAddressPolicy.IsPrivate(address), country = geo.Database?.Lookup(address)?.CountryCode })
                : Results.BadRequest(new ApiError("errors.badAddress")));
    }

    internal static ThroughputDto Throughput(SessionManager s, string? connectionKey, string? app, int buckets)
    {
        var session = s.Current;
        var packets = session?.Packets.Snapshot() ?? [];
        if (connectionKey is not null) packets = packets.Where(p => p.Analysis.ConnectionKey == connectionKey).ToList();
        var tracker = session?.Tracker;
        var byKey = tracker?.Connections.ToDictionary(c => c.Key) ?? new Dictionary<string, Connection>();

        string AppOf(PacketInfo p) => p.Analysis.ConnectionKey is { } k && byKey.TryGetValue(k, out var c) ? c.Process?.Name ?? "?" : "?";
        if (app is not null) packets = packets.Where(p => AppOf(p) == app).ToList();
        if (packets.Count == 0) return new ThroughputDto(0, 1000, [], [], []);

        var start = packets.Min(p => p.Raw.Timestamp.ToUnixTimeMilliseconds());
        var end = packets.Max(p => p.Raw.Timestamp.ToUnixTimeMilliseconds());
        var wanted = Math.Max(1, (end - start) / buckets + 1);
        var bucketMs = BucketSteps.FirstOrDefault(step => step >= wanted, BucketSteps[^1]);
        var count = (int)((end - start) / bucketMs) + 1;

        var outbound = new long[count];
        var inbound = new long[count];
        var perApp = new Dictionary<string, long[]>();
        foreach (var p in packets)
        {
            var i = (int)((p.Raw.Timestamp.ToUnixTimeMilliseconds() - start) / bucketMs);
            var bytes = (long)p.Raw.OriginalLength;
            if (IsOutbound(p, byKey)) outbound[i] += bytes; else inbound[i] += bytes;
            var name = AppOf(p);
            if (!perApp.TryGetValue(name, out var series)) perApp[name] = series = new long[count];
            series[i] += bytes;
        }

        var apps = perApp.OrderByDescending(kv => kv.Value.Sum()).Take(8).Select(kv => new AppSeriesDto(kv.Key, kv.Value)).ToArray();
        return new ThroughputDto(start, bucketMs, outbound, inbound, apps);
    }

    /// <summary>Client → server is "outbound"; packets without a connection use "private source = ours".</summary>
    private static bool IsOutbound(PacketInfo p, Dictionary<string, Connection> byKey)
    {
        if (p.Analysis.ConnectionKey is { } k && byKey.TryGetValue(k, out var c) && p.Facts.SourceAddress is { } src)
            return c.Client.Address.Equals(src) && (p.Facts.SourcePort is null || c.Client.Port == p.Facts.SourcePort);
        return p.Facts.SourceAddress is { } a && LocalAddressPolicy.IsPrivate(a);
    }

    internal static GeoMapDto GeoMap(SessionManager s, GeoIpDatabase? database)
    {
        var connections = s.Current?.Tracker?.Connections ?? [];
        var countries = new Dictionary<string, CountryAccumulator>();
        long localConnections = 0, localBytes = 0, unknownConnections = 0, unknownBytes = 0;

        foreach (var c in connections)
        {
            var total = c.BytesFromClient + c.BytesFromServer;
            // The remote side is the public one (usually the server, but inbound connections flip it).
            var serverPublic = !LocalAddressPolicy.IsPrivate(c.Server.Address);
            var clientPublic = !LocalAddressPolicy.IsPrivate(c.Client.Address);
            if (!serverPublic && !clientPublic) { localConnections++; localBytes += total; continue; }
            var remote = serverPublic ? c.Server.Address : c.Client.Address;
            var sent = serverPublic ? c.BytesFromClient : c.BytesFromServer;
            var received = total - sent;

            var code = database?.Lookup(remote)?.CountryCode;
            if (code is null) { unknownConnections++; unknownBytes += total; continue; }
            if (!countries.TryGetValue(code, out var acc)) countries[code] = acc = new CountryAccumulator();
            acc.Add(c, remote, sent, received);
        }

        return new GeoMapDto(
            database is not null,
            countries.OrderByDescending(kv => kv.Value.Sent + kv.Value.Received).Select(kv => kv.Value.ToDto(kv.Key)).ToArray(),
            new GeoBucketDto(localConnections, localBytes),
            new GeoBucketDto(unknownConnections, unknownBytes));
    }

    private sealed class CountryAccumulator
    {
        private readonly Dictionary<string, long> _apps = new();
        private readonly Dictionary<string, (string Address, string? Domain, long Bytes)> _hosts = new();
        public long Sent, Received, Connections, Packets;

        public void Add(Connection c, IPAddress remote, long sent, long received)
        {
            Sent += sent; Received += received; Connections++; Packets += c.Packets;
            var app = c.Process?.Name;
            if (app is not null) _apps[app] = _apps.GetValueOrDefault(app) + sent + received;
            var key = remote.ToString();
            var host = _hosts.TryGetValue(key, out var h) ? h : (Address: key, Domain: c.Domain, Bytes: 0L);
            _hosts[key] = (key, host.Domain ?? c.Domain, host.Bytes + sent + received);
        }

        public CountryDto ToDto(string code) => new(
            code, Sent, Received, Connections, Packets,
            _apps.OrderByDescending(kv => kv.Value).Take(5).Select(kv => kv.Key).ToArray(),
            _hosts.Values.OrderByDescending(h => h.Bytes).Take(8).Select(h => new HostDto(h.Address, h.Domain, h.Bytes)).ToArray());
    }
}

public sealed record ProtocolShareDto(string Protocol, long Packets, long Bytes);
public sealed record AppSeriesDto(string Name, long[] Bytes);
public sealed record ThroughputDto(long StartMs, long BucketMs, long[] Outbound, long[] Inbound, AppSeriesDto[] Apps);
public sealed record GeoStatusDto(bool Available, string Attribution, int Ranges);
public sealed record HostDto(string Address, string? Domain, long Bytes);
public sealed record CountryDto(string Code, long Sent, long Received, long Connections, long Packets, string[] Apps, HostDto[] Hosts);
public sealed record GeoBucketDto(long Connections, long Bytes);
public sealed record GeoMapDto(bool Available, CountryDto[] Countries, GeoBucketDto Local, GeoBucketDto Unknown);
