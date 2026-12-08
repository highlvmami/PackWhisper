using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Insights.Analysis;

/// <summary>
/// One finding of an analysis. The UI turns <see cref="Key"/> and <see cref="Args"/> into text
/// (i18n <c>findings.*</c>); every finding also has a <c>.benign</c> text naming harmless explanations.
/// </summary>
public sealed record Finding(
    string Id,
    InsightLevel Level,
    string Key,
    IReadOnlyDictionary<string, string> Args,
    double Time,
    string? Connection,
    IReadOnlyList<long> Packets);
