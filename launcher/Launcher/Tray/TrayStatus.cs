using Jukebox.Launcher.Server;

namespace Jukebox.Launcher.Tray;

// What the tray and the status window say about the server. Detail is the
// next step for the user, empty when there is nothing for them to do.
public sealed record TrayStatus(string Headline, string Detail, TrayIconKind Icon)
{
    public string Tooltip => Detail.Length == 0 ? $"Jukebox: {Headline}" : $"Jukebox: {Headline}. {Detail}";

    public static TrayStatus From(ServerProcessState state, string detail, int port)
    {
        return state switch
        {
            ServerProcessState.Failed => new TrayStatus(
                "Not running",
                detail.Length == 0
                    ? "Choose Restart server from the tray menu to try again."
                    : detail,
                TrayIconKind.Error),
            ServerProcessState.NotInstalled => new TrayStatus(
                "Installing",
                "Jukebox is downloading the server. This takes a minute on the first run.",
                TrayIconKind.Busy),
            ServerProcessState.Restarting => new TrayStatus("Restarting", string.Empty, TrayIconKind.Busy),
            ServerProcessState.Running => new TrayStatus(
                $"Running on port {port}",
                string.Empty,
                TrayIconKind.Running),
            ServerProcessState.Starting => new TrayStatus("Starting", string.Empty, TrayIconKind.Busy),
            _ => new TrayStatus(
                "Stopped",
                "Choose Restart server from the tray menu to start it.",
                TrayIconKind.Error),
        };
    }
}
