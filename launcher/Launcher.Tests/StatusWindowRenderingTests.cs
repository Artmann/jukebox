using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Jukebox.Launcher.ViewModels;
using Jukebox.Launcher.Views;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class StatusWindowRenderingTests
{
    [AvaloniaFact]
    public void RendersTheStatusAndAddresses()
    {
        var window = Show(new StatusSources
        {
            LanAddresses = new FakeLanAddressProvider("192.168.1.20"),
            ProcessManager = new FakeServerProcessManager(ServerProcessState.Running, string.Empty),
            Settings = new MemorySettingsStore(LauncherSettings.Default),
        });

        Assert.Equal(
            new
            {
                Headline = (string?)"Running on port 1990",
                Lan = (string?)"http://192.168.1.20:1990",
                Launcher = (string?)"Launcher 0.4.0",
                Local = (string?)"http://localhost:1990",
                NoLanVisible = false,
                QrVisible = true,
            },
            new
            {
                Headline = window.GetByTestId<TextBlock>("status-headline").Text,
                Lan = window.GetByTestId<SelectableTextBlock>("status-lan-address").Text,
                Launcher = window.GetByTestId<TextBlock>("status-launcher-installed").Text,
                Local = window.GetByTestId<SelectableTextBlock>("status-local-address").Text,
                NoLanVisible = window.GetByTestId<TextBlock>("status-no-lan").IsVisible,
                QrVisible = window.GetByTestId<Image>("status-qr-code").IsVisible,
            });

        window.Close();
    }

    [AvaloniaFact]
    public void ExplainsHowToReachOtherDevicesWithoutANetwork()
    {
        var window = Show(new StatusSources { LanAddresses = new FakeLanAddressProvider(null) });

        Assert.Equal(
            (true, false, false),
            (
                window.GetByTestId<TextBlock>("status-no-lan").IsVisible,
                window.GetByTestId<SelectableTextBlock>("status-lan-address").IsVisible,
                window.GetByTestId<Button>("status-copy-lan").IsVisible));

        window.Close();
    }

    [AvaloniaFact]
    public void HidesRestartToUpdateWithoutALauncherUpdate()
    {
        var window = Show(StatusSources.None);

        Assert.False(window.GetByTestId<Button>("status-restart-to-update").IsVisible);

        window.Close();
    }

    private static StatusWindow Show(StatusSources sources)
    {
        var window = new StatusWindow { DataContext = new StatusViewModel("0.4.0", sources) };

        window.Show();

        return window;
    }
}
