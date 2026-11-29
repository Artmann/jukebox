using Jukebox.Launcher.Server;
using Jukebox.Launcher.Tray;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class TrayStatusTests
{
    [Fact]
    public void RunningShowsThePort()
    {
        var status = TrayStatus.From(ServerProcessState.Running, string.Empty, 2001);

        Assert.Equal(new TrayStatus("Running on port 2001", string.Empty, TrayIconKind.Running), status);
        Assert.Equal("Jukebox: Running on port 2001", status.Tooltip);
    }

    [Fact]
    public void FailedShowsTheReason()
    {
        var status = TrayStatus.From(ServerProcessState.Failed, "Port 1990 is in use.", 1990);

        Assert.Equal(new TrayStatus("Not running", "Port 1990 is in use.", TrayIconKind.Error), status);
        Assert.Equal("Jukebox: Not running. Port 1990 is in use.", status.Tooltip);
    }

    [Fact]
    public void FailedWithoutAReasonSaysHowToRecover()
    {
        var status = TrayStatus.From(ServerProcessState.Failed, string.Empty, 1990);

        Assert.Equal(
            new TrayStatus(
                "Not running",
                "Choose Restart server from the tray menu to try again.",
                TrayIconKind.Error),
            status);
    }

    [Fact]
    public void NotInstalledExplainsTheFirstDownload()
    {
        var status = TrayStatus.From(ServerProcessState.NotInstalled, string.Empty, 1990);

        Assert.Equal(
            new TrayStatus(
                "Installing",
                "Jukebox is downloading the server. This takes a minute on the first run.",
                TrayIconKind.Busy),
            status);
    }

    [Theory]
    [InlineData(ServerProcessState.Restarting, "Restarting")]
    [InlineData(ServerProcessState.Starting, "Starting")]
    public void TransitionsShowTheBusyIcon(ServerProcessState state, string headline)
    {
        var status = TrayStatus.From(state, string.Empty, 1990);

        Assert.Equal(new TrayStatus(headline, string.Empty, TrayIconKind.Busy), status);
        Assert.Equal($"Jukebox: {headline}", status.Tooltip);
    }
}
