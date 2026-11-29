using System.Collections.Generic;
using Jukebox.Launcher.Platform;

namespace Jukebox.Launcher.Tests;

internal sealed class FakeDesktopShell : IDesktopShell
{
    public List<string> Copied { get; } = new();

    public bool CopySucceeds { get; set; } = true;

    public List<string> OpenedFolders { get; } = new();

    public List<string> OpenedUrls { get; } = new();

    public bool CopyText(string text)
    {
        if (CopySucceeds)
        {
            Copied.Add(text);
        }

        return CopySucceeds;
    }

    public bool OpenFolder(string path)
    {
        OpenedFolders.Add(path);

        return true;
    }

    public bool OpenUrl(string url)
    {
        OpenedUrls.Add(url);

        return true;
    }
}
