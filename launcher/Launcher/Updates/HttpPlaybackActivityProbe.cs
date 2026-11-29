using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Updates;

public sealed class HttpPlaybackActivityProbe : IPlaybackActivityProbe, IDisposable
{
    private readonly HttpClient httpClient;
    private readonly Func<int> portProvider;

    public HttpPlaybackActivityProbe(Func<int> portProvider)
    {
        ArgumentNullException.ThrowIfNull(portProvider);

        this.portProvider = portProvider;
        httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    }

    public void Dispose() => httpClient.Dispose();

    public async Task<int?> GetActiveStreamsAsync(CancellationToken cancellationToken)
    {
        var url = $"http://127.0.0.1:{portProvider()}/api/launcher/activity";

        try
        {
            using var response = await httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            using var document = JsonDocument.Parse(body);

            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("activeStreams", out var activeStreams)
                && activeStreams.TryGetInt32(out var count))
            {
                return count;
            }

            return null;
        }
        catch (Exception error) when (error is HttpRequestException or JsonException
            or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
