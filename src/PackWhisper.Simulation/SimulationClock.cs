namespace PackWhisper.Simulation;

/// <summary>
/// Simulated time. Every simulation runs on virtual time and a seeded random generator,
/// never on the wall clock, so the same parameters + seed always give the same result
/// (required for D6 shareable scenarios and for unit tests).
/// </summary>
public sealed class SimulationClock
{
    public TimeSpan Now { get; private set; }

    public void AdvanceTo(TimeSpan time)
    {
        if (time < Now) throw new ArgumentOutOfRangeException(nameof(time), "Simulated time cannot go backwards.");
        Now = time;
    }
}
