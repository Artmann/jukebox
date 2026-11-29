using System.Net;
using Jukebox.Launcher.Network;

namespace Jukebox.Launcher.Tests;

internal sealed class FakeLanAddressProvider : ILanAddressProvider
{
    public FakeLanAddressProvider(string? address)
    {
        Address = address is null ? null : IPAddress.Parse(address);
    }

    public IPAddress? Address { get; set; }

    public IPAddress? FindAddress() => Address;
}
