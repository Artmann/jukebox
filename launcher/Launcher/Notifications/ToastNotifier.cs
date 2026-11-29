using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Jukebox.Launcher.Views;

namespace Jukebox.Launcher.Notifications;

// A small window in the corner of the screen, because tray balloon and
// notification center APIs differ on every platform and need packaging
// identity on some of them. A new toast replaces the one on screen.
public sealed class ToastNotifier : INotifier
{
    private static readonly TimeSpan DisplayTime = TimeSpan.FromSeconds(8);
    private const int ScreenMargin = 16;

    private ToastWindow? current;

    public void Show(string title, string message)
    {
        Dispatcher.UIThread.Post(() => ShowOnUiThread(title, message));
    }

    private static void PlaceInCorner(Window window)
    {
        var screen = window.Screens.Primary;

        if (screen is null)
        {
            return;
        }

        var area = screen.WorkingArea;
        var scaling = screen.Scaling;
        var width = (int)(window.Bounds.Width * scaling);
        var height = (int)(window.Bounds.Height * scaling);
        var margin = (int)(ScreenMargin * scaling);
        var x = area.Right - width - margin;

        // The macOS menu bar and its icons sit at the top of the screen.
        var y = OperatingSystem.IsMacOS() ? area.Y + margin : area.Bottom - height - margin;

        window.Position = new PixelPoint(x, y);
    }

    private void ShowOnUiThread(string title, string message)
    {
        current?.Close();

        var window = new ToastWindow();

        window.SetMessage(title, message);
        window.Opened += (_, _) => PlaceInCorner(window);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(current, window))
            {
                current = null;
            }
        };

        current = window;
        window.Show();

        DispatcherTimer.RunOnce(window.Close, DisplayTime);
    }
}
