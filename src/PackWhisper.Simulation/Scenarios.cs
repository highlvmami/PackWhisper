using System.Text.Json;
using System.Text.Json.Serialization;

namespace PackWhisper.Simulation;

/// <summary>Which experiment a scenario belongs to: D1 reno, D2 race, D3 window (Go-Back-N and Selective Repeat side by side), D4 saw (stop-and-wait).</summary>
public static class ScenarioKinds
{
    public const string Reno = "reno", Race = "race", Window = "window", StopAndWait = "saw";
    // Stage 10 (K1-K6).
    public const string Routing = "routing", Nat = "nat", Switch = "switch", Mac = "mac", Dns = "dns", Http = "http";
    public static readonly IReadOnlyList<string> All = [Reno, Race, Window, StopAndWait, Routing, Nat, Switch, Mac, Dns, Http];
}

/// <summary>
/// D6 — a shareable scenario (<c>.pwscenario</c>, JSON): kind + parameters + seed. Whoever opens it sees exactly the same
/// simulation, because the engines are deterministic.
/// </summary>
public sealed record Scenario(
    string Kind,
    string Name = "",
    TcpAlgorithm Algorithm = TcpAlgorithm.Reno,
    TcpParams? Tcp = null,
    ArqParams? Arq = null,
    RoutingParams? Routing = null,
    NatParams? Nat = null,
    SwitchParams? Switch = null,
    MacParams? Mac = null,
    DnsCacheParams? Dns = null,
    HttpParams? Http = null)
{
    public const string Format = "pwscenario";
    public const int Version = 1;

    public Scenario Normalized() => this with
    {
        Name = Name.Length > 120 ? Name[..120] : Name,
        Tcp = (Tcp ?? new TcpParams()).Normalize(),
        Arq = (Arq ?? new ArqParams()).Normalize(),
        Routing = (Routing ?? new RoutingParams()).Normalize(),
        Nat = (Nat ?? new NatParams()).Normalize(),
        Switch = (Switch ?? new SwitchParams()).Normalize(),
        Mac = (Mac ?? new MacParams()).Normalize(),
        Dns = (Dns ?? new DnsCacheParams()).Normalize(),
        Http = (Http ?? new HttpParams()).Normalize(),
    };
}

public sealed record ScenarioOpenResult(Scenario? Scenario, string? Error);

public static class ScenarioFile
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public const int MaxBytes = 64 * 1024;

    public static string Serialize(Scenario scenario)
    {
        var s = scenario.Normalized();
        return JsonSerializer.Serialize(new { format = Scenario.Format, version = Scenario.Version, kind = s.Kind, name = s.Name, algorithm = s.Algorithm, tcp = s.Tcp, arq = s.Arq, routing = s.Routing, nat = s.Nat, @switch = s.Switch, mac = s.Mac, dns = s.Dns, http = s.Http }, Options);
    }

    /// <summary>Reads and checks a scenario file. Error values are i18n keys (<c>lab.errors.*</c>).</summary>
    public static ScenarioOpenResult Parse(string json)
    {
        if (json.Length > MaxBytes) return new(null, "lab.errors.tooBig");
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || format.GetString() != Scenario.Format)
                return new(null, "lab.errors.notScenario");
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || version.GetInt32() > Scenario.Version)
                return new(null, "lab.errors.newerVersion");
            var scenario = JsonSerializer.Deserialize<Scenario>(json, Options);
            if (scenario is null || !ScenarioKinds.All.Contains(scenario.Kind)) return new(null, "lab.errors.unknownKind");
            return new(scenario.Normalized(), null);
        }
        catch (JsonException) { return new(null, "lab.errors.notScenario"); }
        catch (InvalidOperationException) { return new(null, "lab.errors.notScenario"); }
    }
}

/// <summary>D5 — ready-made scenarios.</summary>
public static class ScenarioPresets
{
    public sealed record Preset(string Id, TcpParams Tcp, ArqParams Arq);

    public static IReadOnlyList<Preset> All { get; } =
    [
        // Nothing goes wrong: shows pure slow start, then the window limit.
        new("lossless", new TcpParams(Segments: 400, RttMs: 100, LossRate: 0, BandwidthMbps: 20, BufferPackets: 400), new ArqParams(LossRate: 0)),
        // A long path: everything takes longer and the window needs many round trips to open.
        new("highLatency", new TcpParams(Segments: 400, RttMs: 400, LossRate: 0.002, BandwidthMbps: 20, BufferPackets: 200), new ArqParams(RttMs: 400, LossRate: 0.1, TimeoutMs: 600)),
        // A small queue in front of a slow link: the sender fills it and loses packets (sawtooth).
        new("congested", new TcpParams(Segments: 1500, RttMs: 100, LossRate: 0, BandwidthMbps: 5, BufferPackets: 25, InitialSsthresh: 1000), new ArqParams(LossRate: 0.3, WindowSize: 6, Segments: 16)),
    ];
}
