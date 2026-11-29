using System.Collections.Generic;
using Jukebox.Launcher.Notifications;

namespace Jukebox.Launcher.Tests;

internal sealed class FakeNotifier : INotifier
{
    public List<(string Title, string Message)> Shown { get; } = new();

    public void Show(string title, string message) => Shown.Add((title, message));
}
