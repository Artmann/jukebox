using System.Collections.Generic;

namespace Jukebox.Launcher.Server;

public sealed record ServerProcessStartInfo(
    string ExecutablePath,
    string WorkingDirectory,
    string LogFilePath)
{
    public string Arguments { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>();
}
