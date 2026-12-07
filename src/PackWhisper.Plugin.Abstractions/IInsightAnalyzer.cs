namespace PackWhisper.Plugin.Abstractions;

/// <param name="Id">Unique id, e.g. <c>builtin.port-scan</c>.</param>
public sealed record AnalyzerDescriptor(string Id, string Name, string Version);

/// <summary>Severity of an insight. Kept informational on purpose (F3: "not scary").</summary>
public enum InsightLevel { Info, Notice, Warning }

/// <summary>A finding produced by an analyzer.</summary>
/// <param name="MessageKey">i18n key of the explanation text.</param>
/// <param name="Arguments">Values substituted into the translated text.</param>
public sealed record Insight(
    string AnalyzerId,
    InsightLevel Level,
    DateTimeOffset Timestamp,
    string MessageKey,
    IReadOnlyDictionary<string, string> Arguments);

/// <summary>
/// Analyzer plugin (O1, used by the F and N feature groups from stage 7).
/// Receives the <see cref="NetEvent"/> stream and publishes <see cref="Insight"/>s.
/// </summary>
public interface IInsightAnalyzer
{
    AnalyzerDescriptor Descriptor { get; }

    /// <summary>Called for every event in order. Must be fast; heavy work belongs on a background task.</summary>
    void OnEvent(NetEvent netEvent);

    /// <summary>Current findings.</summary>
    IReadOnlyList<Insight> GetInsights();

    /// <summary>Forget all state (new session).</summary>
    void Reset();
}
