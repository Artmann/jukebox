using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Updates;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class PlaybackIdleGateTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(null)]
    public async Task OpensRightAwayWhenNothingIsPlaying(int? activeStreams)
    {
        var clock = new FakeClock();
        var gate = clock.BuildGate(activeStreams);

        await gate.WaitUntilIdleAsync(CancellationToken.None);

        Assert.Empty(clock.Delays);
    }

    [Fact]
    public async Task WaitsUntilNothingHasPlayedForTheIdlePeriod()
    {
        var clock = new FakeClock();

        // Playing for two polls, then idle. The gate needs ten idle minutes
        // after the last poll that saw playback.
        var gate = clock.BuildGate(2, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        await gate.WaitUntilIdleAsync(CancellationToken.None);

        Assert.Equal(11, clock.Delays.Count);
        Assert.Equal(TimeSpan.FromMinutes(11), clock.Elapsed);
    }

    private sealed class FakeClock
    {
        private readonly DateTimeOffset start = new(2026, 11, 29, 20, 0, 0, TimeSpan.Zero);

        private DateTimeOffset now;

        public FakeClock()
        {
            now = start;
        }

        public List<TimeSpan> Delays { get; } = new();

        public TimeSpan Elapsed => now - start;

        public PlaybackIdleGate BuildGate(params int?[] readings)
        {
            var queue = new Queue<int?>(readings);

            return new PlaybackIdleGate(
                new ScriptedProbe(queue),
                (duration, _) =>
                {
                    Delays.Add(duration);
                    now += duration;

                    return Task.CompletedTask;
                },
                () => now,
                TimeSpan.FromMinutes(10),
                TimeSpan.FromMinutes(1));
        }
    }

    private sealed class ScriptedProbe : IPlaybackActivityProbe
    {
        private readonly Queue<int?> readings;

        public ScriptedProbe(Queue<int?> readings)
        {
            this.readings = readings;
        }

        public Task<int?> GetActiveStreamsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(readings.Count > 0 ? readings.Dequeue() : 0);
    }
}
