using PackWhisper.Tools.Net;

namespace PackWhisper.Tools.Tests;

public class SpeedTestTests
{
    private sealed class FakeTransport(double idleMs, double loadedMs, bool fail = false) : ISpeedTransport
    {
        private volatile bool _busy;
        public Task<double> LatencyAsync(CancellationToken ct) => fail ? throw new HttpRequestException("offline") : Task.FromResult(_busy ? loadedMs : idleMs);

        public async Task DownloadAsync(long bytes, Action<long> received, CancellationToken ct)
        {
            _busy = true;
            try { for (var i = 0; i < 10; i++) { await Task.Delay(10, ct); received(125_000); } }
            finally { _busy = false; }
        }

        public async Task UploadAsync(long bytes, Action<long> sent, CancellationToken ct)
        {
            _busy = true;
            try { for (var i = 0; i < 10; i++) { await Task.Delay(10, ct); sent(62_500); } }
            finally { _busy = false; }
        }
    }

    private static SpeedTest Quick(ISpeedTransport t) => new(t) { Streams = 2, Duration = TimeSpan.FromMilliseconds(400) };

    [Fact]
    public async Task Measures_speed_and_grades_the_extra_delay_under_load()
    {
        var r = await Quick(new FakeTransport(20, 150)).RunAsync(CancellationToken.None);
        Assert.Null(r.Error);
        Assert.True(r.DownloadMbps > 0 && r.UploadMbps > 0);
        Assert.Equal(20, r.Idle.MedianMs);
        Assert.Equal("C", r.Grade);
        Assert.InRange(r.BufferbloatMs ?? 0, 100, 140);
    }

    [Fact]
    public async Task A_line_whose_delay_stays_flat_gets_the_top_grade()
    {
        var r = await Quick(new FakeTransport(20, 22)).RunAsync(CancellationToken.None);
        Assert.Equal("A+", r.Grade);
    }

    [Fact]
    public async Task Network_failure_becomes_an_error_in_the_result()
    {
        var r = await Quick(new FakeTransport(0, 0, fail: true)).RunAsync(CancellationToken.None);
        Assert.NotNull(r.Error);
        Assert.Equal("-", r.Grade);
    }

    [Theory]
    [InlineData(2, "A+")]
    [InlineData(20, "A")]
    [InlineData(50, "B")]
    [InlineData(100, "C")]
    [InlineData(300, "D")]
    [InlineData(900, "F")]
    public void Grade_scale(double bloat, string grade) => Assert.Equal(grade, SpeedTest.Grade(bloat));

    [Fact]
    public void Stats_use_the_median_and_the_average_change_for_jitter()
    {
        var s = SpeedTest.Stats([10, 30, 20]);
        Assert.Equal(20, s.MedianMs);
        Assert.Equal(15, s.JitterMs);
        Assert.Equal(30, s.MaxMs);
    }
}
