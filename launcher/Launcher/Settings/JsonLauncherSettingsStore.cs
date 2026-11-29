using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.Settings;

public sealed class JsonLauncherSettingsStore : ILauncherSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly object lockObject = new();
    private readonly ILauncherLog log;
    private readonly string path;

    private LauncherSettings current;

    public JsonLauncherSettingsStore(string path, ILauncherLog log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(log);

        this.log = log;
        this.path = path;
        current = Load();
    }

    public event EventHandler<LauncherSettingsChangedEventArgs>? Changed;

    public LauncherSettings Current
    {
        get
        {
            lock (lockObject)
            {
                return current;
            }
        }
    }

    // Throws IOException or UnauthorizedAccessException when the file can't
    // be written, so the settings screen can tell the user.
    public void Save(LauncherSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var portError = LauncherSettingsValidator.ValidatePort(settings.Port);

        if (portError is not null)
        {
            throw new ArgumentException(portError, nameof(settings));
        }

        LauncherSettings previous;

        lock (lockObject)
        {
            var directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Write then rename, so a crash mid-write can't leave a half
            // written file that resets every setting on the next launch.
            var temporaryPath = path + ".tmp";

            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporaryPath, path, overwrite: true);

            previous = current;
            current = settings;
        }

        if (previous != settings)
        {
            Changed?.Invoke(this, new LauncherSettingsChangedEventArgs(previous, settings));
        }
    }

    private LauncherSettings Load()
    {
        if (!File.Exists(path))
        {
            return LauncherSettings.Default;
        }

        try
        {
            var settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path), JsonOptions);

            if (settings is null)
            {
                return LauncherSettings.Default;
            }

            if (LauncherSettingsValidator.ValidatePort(settings.Port) is { } portError)
            {
                log.Error(
                    $"{path} has port {settings.Port}, which can't be used. {portError} "
                    + $"Using {LauncherSettings.Default.Port} instead.");

                return settings with { Port = LauncherSettings.Default.Port };
            }

            return settings;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            log.Error(
                $"Couldn't read the settings in {path}: {error.Message}. "
                + "Using the default settings. Change them from the Settings tab to save a new file.");

            return LauncherSettings.Default;
        }
    }
}
