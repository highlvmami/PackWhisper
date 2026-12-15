using System.Net;
using System.Net.Sockets;
using PackWhisper.Server.Hosting;
using PackWhisper.Tools.Geo;
using PackWhisper.Tools.Net;

namespace PackWhisper.Server.Api;

/// <summary>Holds the pieces the network tools use, so tests can replace the parts that would touch the network.</summary>
public sealed class ToolsService(ServerOptions options, GeoService geo)
{
    public IPinger Pinger { get; set; } = new SystemPinger();
    public IDnsTransport DnsTransport { get; set; } = new UdpTcpDnsTransport();
    public IArpProber Arp { get; set; } = new SystemArpProber();
    private readonly Lazy<DeviceInventory> _inventory = new(() => new DeviceInventory(Path.Combine(options.Paths.DataDirectory, "device-inventory.json")));
    public DeviceInventory Inventory => _inventory.Value;
    public Func<CancellationToken, Task<WifiReport>> WifiScan { get; set; } = PackWhisper.Tools.Net.WifiScan.ScanAsync;
    public Func<ISpeedTransport> SpeedTransport { get; set; } = () => new CloudflareSpeedTransport();
    public Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; set; } = async (host, ct) => await Dns.GetHostAddressesAsync(host, ct);
    public Func<IPAddress, CancellationToken, Task<string?>> Reverse { get; set; } = async (ip, ct) =>
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(2000);
            var e = await Dns.GetHostEntryAsync(ip.ToString(), cts.Token);
            return e.HostName == ip.ToString() ? null : e.HostName;
        }
        catch { return null; }
    };
    public Func<IReadOnlyList<LanSubnet>> OwnSubnets { get; set; } = LanDiscovery.OwnSubnets;
    public GeoIpDatabase? Geo => geo.Database;
    private readonly Lazy<OuiDatabase?> _oui = new(() => OuiDatabase.TryLoadFromContent(options.ContentRoot));
    public OuiDatabase? Oui => _oui.Value;

    /// <summary>Resolves a host name or literal address to something safe to probe; null for unusable targets.</summary>
    public async Task<IPAddress?> TargetAsync(string text, CancellationToken ct)
    {
        text = text.Trim();
        if (text.Length is 0 or > 253) return null;
        IPAddress? ip;
        if (!IPAddress.TryParse(text, out ip))
        {
            try { ip = (await Resolve(text, ct)).OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault(); }
            catch (Exception) { return null; }
        }
        if (ip == null) return null;
        return IpInfo.Classify(ip) is "multicast" or "broadcast" or "unspecified" ? null : ip;
    }
}

/// <summary>Stage 11: network tools (J1-J6). Each call is one explicit user action; nothing runs in the background.</summary>
public static class ToolsEndpoints
{
    public static void MapToolsApi(this RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tools");

        // Item 2: speed and bufferbloat test. Only runs when the user presses the button; it contacts speed.cloudflare.com.
        t.MapPost("/speed", async (ToolsService tools, HttpContext http) =>
        {
            var transport = tools.SpeedTransport();
            try { return Results.Ok(await new SpeedTest(transport).RunAsync(http.RequestAborted)); }
            finally { (transport as IDisposable)?.Dispose(); }
        });

        // Item 3: nearby Wi-Fi networks from the system's own scan.
        t.MapGet("/wifi", async (ToolsService tools, HttpContext http) => Results.Ok(await tools.WifiScan(http.RequestAborted)));

        // J5: subnet calculator with optional split and VLSM.
        t.MapPost("/subnet", (SubnetRequest r) =>
        {
            var net = SubnetCalculator.Parse(r.Input ?? "");
            if (net == null) return Results.BadRequest(new ApiError("tools.subnet.errors.input"));
            SubnetSplit? split = null;
            if (r.NewPrefix is { } np) split = SubnetCalculator.Divide(net, np);
            else if (r.Requests is { Count: > 0 } req)
                split = SubnetCalculator.Vlsm(net, req.Take(64).Select(x => (string.IsNullOrWhiteSpace(x.Name) ? "?" : x.Name, x.Hosts)).ToList());
            return Results.Ok(new SubnetResponse(net, split));
        });

        // J6: what an address is, with an optional reverse name.
        t.MapPost("/ipinfo", async (InputRequest r, ToolsService s, CancellationToken ct) =>
        {
            if (!IPAddress.TryParse((r.Input ?? "").Trim(), out var ip)) return Results.BadRequest(new ApiError("tools.ip.errors.input"));
            var name = await s.Reverse(ip, ct);
            return Results.Ok(IpInfo.Describe(ip.ToString(), s.Geo, name));
        });

        // J1: ping.
        t.MapPost("/ping", async (PingRequest r, ToolsService s, CancellationToken ct) =>
        {
            var ip = await s.TargetAsync(r.Target ?? "", ct);
            if (ip == null) return Results.BadRequest(new ApiError("tools.errors.target"));
            return Results.Ok(await PingTools.PingAsync(s.Pinger, ip, r.Target!.Trim(), r.Count ?? 4, r.IntervalMs ?? 1000, r.Size ?? 32, 2000, ct));
        });

        // J2: traceroute, with a reverse name and a country for each hop.
        t.MapPost("/traceroute", async (TraceRequest r, ToolsService s, CancellationToken ct) =>
        {
            var ip = await s.TargetAsync(r.Target ?? "", ct);
            if (ip == null) return Results.BadRequest(new ApiError("tools.errors.target"));
            var run = await PingTools.TraceAsync(s.Pinger, ip, r.Target!.Trim(), r.MaxHops ?? 30, 1500, ct);
            var hops = new List<TraceHopDto>();
            foreach (var h in run.Hops)
            {
                string? name = null, country = null;
                if (h.Address != null && IPAddress.TryParse(h.Address, out var hip))
                {
                    name = await s.Reverse(hip, ct);
                    country = IpInfo.Classify(hip) == "public" ? s.Geo?.Lookup(hip)?.CountryCode : null;
                }
                hops.Add(new TraceHopDto(h.Hop, h.Address, name, country, h.AvgMs, h.Silent, h.Probes.Select(p => p.RttMs).ToList()));
            }
            return Results.Ok(new TraceResponse(run.Target, run.Address, hops, run.Reached));
        });

        // J3: iterative DNS resolution from the root servers.
        t.MapPost("/dns", async (DnsRequest r, ToolsService s, CancellationToken ct) =>
            Results.Ok(await new DnsResolver(s.DnsTransport).ResolveAsync(r.Name ?? "", r.Type ?? "A", ct)));

        // J4: LAN discovery. The subnets offered are the machine's own; the scan itself checks consent again.
        t.MapGet("/lan/subnets", (ToolsService s) => Results.Ok(s.OwnSubnets().Select(x => new LanSubnetDto(x.Interface, x.Address.ToString(), x.Prefix, x.Network.ToString()))));
        t.MapPost("/lan/scan", async (LanScanRequest r, ToolsService s, CancellationToken ct) =>
        {
            var own = s.OwnSubnets();
            var chosen = own.FirstOrDefault(x => r.Network == null || x.Network.ToString() == r.Network);
            if (chosen == null) return Results.BadRequest(new ApiError("tools.lan.errors.noNetwork"));
            var scan = await LanDiscovery.ScanAsync(s.Arp, chosen, own, r.Consent == true, null, s.Oui, ip => s.Reverse(ip, ct), ct);
            // Item 4: remember what the user's own scan found, so a new device can be pointed out next time.
            var isNew = scan.ErrorKey is null ? s.Inventory.Merge(scan.Devices, DateTimeOffset.UtcNow) : [];
            return Results.Ok(new LanScanResponse(scan.Subnet, scan.Probed, scan.Devices, scan.ErrorKey, isNew, s.Inventory.All()));
        });
        t.MapGet("/inventory", (ToolsService s) => Results.Ok(s.Inventory.All()));
        t.MapPut("/inventory/{mac}", (string mac, InventoryEdit e, ToolsService s) => s.Inventory.Describe(mac, e.Name, e.Note) ? Results.Ok(s.Inventory.All()) : Results.NotFound());
        t.MapDelete("/inventory/{mac}", (string mac, ToolsService s) => { s.Inventory.Remove(mac); return Results.Ok(s.Inventory.All()); });
        t.MapDelete("/inventory", (ToolsService s) => { s.Inventory.Clear(); return Results.Ok(s.Inventory.All()); });

        t.MapGet("/status", (ToolsService s) => Results.Ok(new ToolsStatus(s.Geo is not null, s.Oui is not null, GeoIpDatabase.Attribution, OuiDatabase.Attribution)));
    }

    public sealed record InputRequest(string? Input);
    public sealed record VlsmRequest(string? Name, int Hosts);
    public sealed record SubnetRequest(string? Input, int? NewPrefix, List<VlsmRequest>? Requests);
    public sealed record SubnetResponse(SubnetInfo Subnet, SubnetSplit? Split);
    public sealed record PingRequest(string? Target, int? Count, int? IntervalMs, int? Size);
    public sealed record TraceRequest(string? Target, int? MaxHops);
    public sealed record TraceHopDto(int Hop, string? Address, string? Name, string? Country, double? AvgMs, bool Silent, IReadOnlyList<double?> Rtts);
    public sealed record TraceResponse(string Target, string Address, IReadOnlyList<TraceHopDto> Hops, bool Reached);
    public sealed record DnsRequest(string? Name, string? Type);
    public sealed record LanSubnetDto(string Interface, string Address, int Prefix, string Network);
    public sealed record LanScanResponse(string Subnet, int Probed, IReadOnlyList<LanDevice> Devices, string? ErrorKey, IReadOnlyList<string> NewMacs, IReadOnlyList<InventoryDevice> Inventory);
    public sealed record InventoryEdit(string? Name, string? Note);
    public sealed record LanScanRequest(string? Network, bool? Consent);
    public sealed record ToolsStatus(bool Geo, bool Oui, string GeoAttribution, string OuiAttribution);
}
