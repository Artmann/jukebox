namespace Jukebox.Launcher.Settings;

public static class LauncherSettingsValidator
{
    public const int MaximumPort = 65535;
    public const int MinimumPort = 1024;

    // Returns a message the user can act on, or null when the port is fine.
    // Ports below 1024 need administrator rights on macOS and Linux.
    public static string? ValidatePort(int port)
    {
        if (port < MinimumPort || port > MaximumPort)
        {
            return $"The port must be a number between {MinimumPort} and {MaximumPort}. "
                + "1990 is the default.";
        }

        return null;
    }

    public static string? ValidatePort(string? text)
    {
        if (!int.TryParse(text, out var port))
        {
            return $"\"{text}\" isn't a port number. Enter a number between {MinimumPort} and {MaximumPort}, "
                + "for example 1990.";
        }

        return ValidatePort(port);
    }
}
