using System;
using System.IO;
using System.Text.Json;
using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.Updates;

public sealed class JsonUpdateStateStore : IUpdateStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly object lockObject = new();
    private readonly ILauncherLog log;
    private readonly string path;

    private UpdateState current;

    public JsonUpdateStateStore(string path, ILauncherLog log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(log);

        this.log = log;
        this.path = path;
        current = Load();
    }

    public UpdateState Current
    {
        get
        {
            lock (lockObject)
            {
                return current;
            }
        }
    }

    // Losing this file only means a bad version may be retried, so a failed
    // write is logged instead of failing the update.
    public void Save(UpdateState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (lockObject)
        {
            current = state;

            try
            {
                var directory = Path.GetDirectoryName(path);

                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var temporaryPath = path + ".tmp";

                File.WriteAllText(temporaryPath, JsonSerializer.Serialize(state, JsonOptions));
                File.Move(temporaryPath, path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                log.Error($"Couldn't save the update state to {path}: {error.Message}.");
            }
        }
    }

    private UpdateState Load()
    {
        if (!File.Exists(path))
        {
            return UpdateState.Empty;
        }

        try
        {
            return JsonSerializer.Deserialize<UpdateState>(File.ReadAllText(path), JsonOptions)
                ?? UpdateState.Empty;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            log.Error($"Couldn't read the update state in {path}: {error.Message}. Starting fresh.");

            return UpdateState.Empty;
        }
    }
}
