using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Learning;

public sealed record StepCheck(bool Done, long? Sequence, long? Packet, string? Kind);

/// <summary>E2: a lesson step "watch" is finished when the capture holds an event of the named kind, newer than the moment the step began.</summary>
public static class StepChecker
{
    /// <param name="sinceSequence">Only events after this event sequence count; null means "anything in the open capture" (for files and demo captures).</param>
    public static StepCheck Check(IReadOnlyList<NetEvent> events, IReadOnlyList<string> watch, long? sinceSequence)
    {
        var kinds = new HashSet<NetEventKind>();
        foreach (var w in watch) if (Enum.TryParse<NetEventKind>(w, out var k)) kinds.Add(k);
        if (kinds.Count == 0) return new StepCheck(false, null, null, null);
        foreach (var e in events)
        {
            if (sinceSequence is { } s && e.Sequence <= s) continue;
            if (kinds.Contains(e.Kind)) return new StepCheck(true, e.Sequence, e.PacketNumbers.Count > 0 ? e.PacketNumbers[0] : null, e.Kind.ToString());
        }
        return new StepCheck(false, null, null, null);
    }

    public static long LastSequence(IReadOnlyList<NetEvent> events) => events.Count == 0 ? 0 : events.Max(e => e.Sequence);
}
