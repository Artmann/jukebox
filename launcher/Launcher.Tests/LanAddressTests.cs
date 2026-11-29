using System.Net;
using Jukebox.Launcher.Network;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class LanAddressTests
{
    [Fact]
    public void PrefersTheAdapterWithAGateway()
    {
        var address = SystemLanAddressProvider.Choose(new[]
        {
            new LanAddressCandidate(IPAddress.Parse("10.0.0.5"), false, false),
            new LanAddressCandidate(IPAddress.Parse("192.168.1.20"), true, false),
        });

        Assert.Equal(IPAddress.Parse("192.168.1.20"), address);
    }

    [Fact]
    public void PrefersARealAdapterOverAVirtualOne()
    {
        var address = SystemLanAddressProvider.Choose(new[]
        {
            new LanAddressCandidate(IPAddress.Parse("172.17.0.1"), true, true),
            new LanAddressCandidate(IPAddress.Parse("192.168.1.20"), true, false),
        });

        Assert.Equal(IPAddress.Parse("192.168.1.20"), address);
    }

    [Fact]
    public void IgnoresLoopbackLinkLocalAndIpv6Addresses()
    {
        var address = SystemLanAddressProvider.Choose(new[]
        {
            new LanAddressCandidate(IPAddress.Loopback, true, false),
            new LanAddressCandidate(IPAddress.Parse("169.254.10.10"), true, false),
            new LanAddressCandidate(IPAddress.Parse("fe80::1"), true, false),
        });

        Assert.Null(address);
    }

    [Fact]
    public void FormatsTheAddresses()
    {
        Assert.Equal(
            ("http://192.168.1.20:1990", "http://localhost:1990"),
            (ServerAddresses.Lan(IPAddress.Parse("192.168.1.20"), 1990), ServerAddresses.Local(1990)));
    }
}
