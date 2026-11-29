using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Server;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class HttpServerProbeTests
{
    [Fact]
    public async Task ReportsAListeningPortAsInUse()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);

        listener.Start();

        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var probe = new HttpServerProbe();

        Assert.True(await probe.IsPortInUseAsync(port, CancellationToken.None));
    }

    [Fact]
    public async Task ReportsAClosedPortAsFree()
    {
        var port = FreePort();
        using var probe = new HttpServerProbe();

        Assert.False(await probe.IsPortInUseAsync(port, CancellationToken.None));
        Assert.False(await probe.RespondsAsync(port, CancellationToken.None));
    }

    [Fact]
    public async Task CountsAnyHttpResponseAsResponding()
    {
        var port = FreePort();
        using var server = new HttpListener();

        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();

        var serve = Task.Run(async () =>
        {
            var context = await server.GetContextAsync();

            context.Response.StatusCode = 404;
            context.Response.Close();
        });

        using var probe = new HttpServerProbe();

        Assert.True(await probe.RespondsAsync(port, CancellationToken.None));

        await serve;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);

        listener.Start();

        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
