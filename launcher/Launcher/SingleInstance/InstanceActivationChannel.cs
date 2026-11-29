using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.SingleInstance;

// A local named pipe (a Unix domain socket on macOS and Linux) that a second
// launch uses to tell the running instance to show itself. CurrentUserOnly
// keeps other users on the same machine from connecting.
public sealed class InstanceActivationChannel : IInstanceActivationSource, IDisposable
{
    private const string ShowCommand = "show";

    private readonly CancellationTokenSource cancellation = new();
    private readonly ILauncherLog log;
    private readonly string pipeName;

    private Task listenTask = Task.CompletedTask;

    public InstanceActivationChannel(string pipeName, ILauncherLog log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentNullException.ThrowIfNull(log);

        this.pipeName = pipeName;
        this.log = log;
    }

    public event EventHandler? Activated;

    // Named pipes on Windows and sockets under /tmp on Linux are shared by
    // every user on the machine, so the name has to be unique per user.
    public static string DefaultPipeName()
    {
        var userBytes = Encoding.UTF8.GetBytes(Environment.UserName);
        var userHash = Convert.ToHexString(SHA256.HashData(userBytes))[..16].ToLowerInvariant();

        return $"jukebox-launcher-{userHash}";
    }

    public static bool TrySignalRunningInstance(string pipeName, TimeSpan timeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.Out,
                PipeOptions.CurrentUserOnly);

            client.Connect((int)timeout.TotalMilliseconds);

            using var writer = new StreamWriter(client) { AutoFlush = true };

            writer.WriteLine(ShowCommand);

            return true;
        }
        catch (Exception error) when (
            error is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        cancellation.Cancel();

        try
        {
            listenTask.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        cancellation.Dispose();
    }

    public void Start()
    {
        listenTask = Task.Run(() => ListenAsync(cancellation.Token));
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                using var reader = new StreamReader(server);
                var command = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);

                if (command == ShowCommand)
                {
                    Activated?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception error)
            {
                log.Error($"Instance activation pipe failed: {error.Message}. Retrying in 1 second.");

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
