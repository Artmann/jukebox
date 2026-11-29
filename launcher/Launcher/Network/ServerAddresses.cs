using System.Net;

namespace Jukebox.Launcher.Network;

public static class ServerAddresses
{
    public static string Lan(IPAddress address, int port) => $"http://{address}:{port}";

    public static string Local(int port) => $"http://localhost:{port}";
}
