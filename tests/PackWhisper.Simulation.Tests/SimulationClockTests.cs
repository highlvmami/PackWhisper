namespace PackWhisper.Simulation.Tests;

// The simulation engines (D, K groups) and their textbook scenario tests arrive in stages 8-9.
public class SimulationClockTests
{
    [Fact]
    public void Simulated_time_only_moves_forward()
    {
        var clock = new SimulationClock();
        clock.AdvanceTo(TimeSpan.FromMilliseconds(100));

        Assert.Equal(TimeSpan.FromMilliseconds(100), clock.Now);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.AdvanceTo(TimeSpan.FromMilliseconds(50)));
    }
}
