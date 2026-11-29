using System.Net;

namespace Jukebox.Launcher.Network;

public interface ILanAddressProvider
{
    // The address other devices on the network can reach this computer at,
    // or null when it isn't connected to one.
    IPAddress? FindAddress();
}
