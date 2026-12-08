using System.Text;
using PackWhisper.Simulation;

namespace PackWhisper.Server.Api;

/// <summary>Stage 9: laboratory simulations (D1-D7). Everything here is computed from the parameters alone; no capture data is involved.</summary>
public static class SimulationEndpoints
{
    public static void MapSimulationApi(this RouteGroupBuilder api)
    {
        var sim = api.MapGroup("/sim");

        // D5: ready-made scenarios.
        sim.MapGet("/presets", () => Results.Ok(ScenarioPresets.All));

        // D1/D2: one algorithm, with the full event list for step mode.
        sim.MapPost("/tcp/run", (TcpRunRequest r) =>
            Results.Ok(TcpSimulator.Run(r.Params ?? new TcpParams(), r.Algorithm ?? TcpAlgorithm.Reno)));

        // D2: Tahoe, Reno and CUBIC under the same loss pattern. Events are left out to keep the answer small.
        sim.MapPost("/tcp/race", (TcpRunRequest r) =>
            Results.Ok(TcpSimulator.Race(r.Params ?? new TcpParams()).Select(x => x with { Events = [] })));

        // D3/D4: one protocol, or Go-Back-N and Selective Repeat on the same loss pattern.
        sim.MapPost("/arq/run", (ArqRunRequest r) =>
            Results.Ok(ArqSimulator.Run(r.Params ?? new ArqParams(), r.Protocol ?? ArqProtocol.GoBackN)));
        sim.MapPost("/arq/compare", (ArqRunRequest r) => Results.Ok(ArqSimulator.Compare(r.Params ?? new ArqParams())));

        // Stage 10 (K1-K6): one run per experiment, computed from the parameters alone.
        sim.MapPost("/routing/run", (ParamsRequest<RoutingParams> r) => Results.Ok(RoutingSimulator.Run(r.Params ?? new RoutingParams())));
        sim.MapPost("/nat/run", (ParamsRequest<NatParams> r) => Results.Ok(NatSimulator.Run(r.Params ?? new NatParams())));
        sim.MapPost("/switch/run", (ParamsRequest<SwitchParams> r) => Results.Ok(SwitchSimulator.Run(r.Params ?? new SwitchParams())));
        sim.MapPost("/mac/run", (ParamsRequest<MacParams> r) => Results.Ok(MacSimulator.Run(r.Params ?? new MacParams())));
        sim.MapPost("/dns/run", (ParamsRequest<DnsCacheParams> r) => Results.Ok(DnsCacheSimulator.Run(r.Params ?? new DnsCacheParams())));
        sim.MapPost("/http/race", (ParamsRequest<HttpParams> r) => Results.Ok(HttpSimulator.Race(r.Params ?? new HttpParams())));

        // D6: open a .pwscenario file (raw JSON body); the answer is the checked, normalized scenario.
        sim.MapPost("/scenario/open", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body, Encoding.UTF8);
            var buffer = new char[ScenarioFile.MaxBytes + 1];
            var read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
            var result = ScenarioFile.Parse(new string(buffer, 0, read));
            return result.Scenario is { } s ? Results.Ok(s) : Results.BadRequest(new ApiError(result.Error ?? "lab.errors.notScenario"));
        });
    }

    public sealed record TcpRunRequest(TcpParams? Params, TcpAlgorithm? Algorithm);

    public sealed record ParamsRequest<T>(T? Params) where T : class;

    public sealed record ArqRunRequest(ArqParams? Params, ArqProtocol? Protocol);
}
