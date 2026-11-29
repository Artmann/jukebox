using System;
using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Updates;

public sealed class PlaybackIdleGate : IPlaybackIdleGate
{
    private readonly Func<TimeSpan, CancellationToken, Task> delay;
    private readonly TimeSpan idlePeriod;
    private readonly Func<DateTimeOffset> nowProvider;
    private readonly TimeSpan pollInterval;
    private readonly IPlaybackActivityProbe probe;

    public PlaybackIdleGate(IPlaybackActivityProbe probe)
        : this(probe, Task.Delay, () => DateTimeOffset.UtcNow, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1))
    {
    }

    public PlaybackIdleGate(
        IPlaybackActivityProbe probe,
        Func<TimeSpan, CancellationToken, Task> delay,
        Func<DateTimeOffset> nowProvider,
        TimeSpan idlePeriod,
        TimeSpan pollInterval)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(delay);
        ArgumentNullException.ThrowIfNull(nowProvider);

        this.probe = probe;
        this.delay = delay;
        this.nowProvider = nowProvider;
        this.idlePeriod = idlePeriod;
        this.pollInterval = pollInterval;
    }

    public TimeSpan IdlePeriod => idlePeriod;

    public async Task WaitUntilIdleAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset? lastPlayingAt = null;

        while (true)
        {
            var activeStreams = await probe.GetActiveStreamsAsync(cancellationToken).ConfigureAwait(false);
            var now = nowProvider();

            if (activeStreams is > 0)
            {
                lastPlayingAt = now;
            }
            else if (lastPlayingAt is null || now - lastPlayingAt.Value >= idlePeriod)
            {
                return;
            }

            await delay(pollInterval, cancellationToken).ConfigureAwait(false);
        }
    }
}
