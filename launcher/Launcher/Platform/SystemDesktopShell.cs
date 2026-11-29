using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.Platform;

public sealed class SystemDesktopShell : IDesktopShell
{
    private static readonly TimeSpan ClipboardTimeout = TimeSpan.FromSeconds(3);

    private readonly ILauncherLog log;

    public SystemDesktopShell(ILauncherLog log)
    {
        ArgumentNullException.ThrowIfNull(log);

        this.log = log;
    }

    public bool CopyText(string text)
    {
        var command = ClipboardCommand();

        if (command is null)
        {
            log.Error(
                "Couldn't copy the address because no clipboard tool was found. "
                + "Install wl-clipboard or xclip, or copy the address from the Jukebox window.");

            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                Arguments = command.Value.Arguments,
                CreateNoWindow = true,
                FileName = command.Value.FileName,
                RedirectStandardInput = true,
                UseShellExecute = false,
            });

            if (process is null)
            {
                return false;
            }

            process.StandardInput.Write(text);
            process.StandardInput.Close();

            if (!process.WaitForExit(ClipboardTimeout))
            {
                process.Kill();
                log.Error(
                    $"Couldn't copy the address because {command.Value.FileName} didn't finish. "
                    + "Copy the address from the Jukebox window instead.");

                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or Win32Exception)
        {
            log.Error(
                $"Couldn't copy the address: {error.Message}. "
                + "Copy the address from the Jukebox window instead.");

            return false;
        }
    }

    public bool OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.Error($"Couldn't open {path}: {error.Message}. Check that the folder exists and you can read it.");

            return false;
        }

        return Launch(path, $"Couldn't open {path}");
    }

    public bool OpenUrl(string url) => Launch(url, $"Couldn't open {url} in your browser");

    private static (string FileName, string Arguments)? ClipboardCommand()
    {
        if (OperatingSystem.IsWindows())
        {
            return (Path.Combine(Environment.SystemDirectory, "clip.exe"), string.Empty);
        }

        if (OperatingSystem.IsMacOS())
        {
            return ("/usr/bin/pbcopy", string.Empty);
        }

        if (Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is not null && FindOnPath("wl-copy") is { } wlCopy)
        {
            return (wlCopy, string.Empty);
        }

        if (FindOnPath("xclip") is { } xclip)
        {
            return (xclip, "-selection clipboard");
        }

        return null;
    }

    private static string? FindOnPath(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, name);

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private bool Launch(string target, string failure)
    {
        try
        {
            var startInfo = OperatingSystem.IsWindows()
                ? new ProcessStartInfo(target) { UseShellExecute = true }
                : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open")
                {
                    ArgumentList = { target },
                    UseShellExecute = false,
                };

            using var process = Process.Start(startInfo);

            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            log.Error($"{failure}: {error.Message}. Open it yourself, or copy the address from the Jukebox window.");

            return false;
        }
    }
}
