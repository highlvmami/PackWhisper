namespace PackWhisper.Simulation;

/// <summary>Placeholders of an explanation sentence (the i18n key lives next to it in the event).</summary>
public static class SimArgs
{
    public static IReadOnlyDictionary<string, string> Of(params (string Name, string Value)[] args) =>
        args.ToDictionary(a => a.Name, a => a.Value);

    public static string N(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}
