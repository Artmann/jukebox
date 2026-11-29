using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Jukebox.Launcher.Network;

public sealed class SystemLanAddressProvider : ILanAddressProvider
{
    private static readonly string[] VirtualAdapterNames =
    [
        "docker", "hyper-v", "virtualbox", "vmware", "vethernet", "wsl", "tailscale", "zerotier",
    ];

    public static IPAddress? Choose(IEnumerable<LanAddressCandidate> candidates)
    {
        return candidates
            .Where(candidate => IsLanAddress(candidate.Address))
            .OrderByDescending(candidate => candidate.HasGateway)
            .ThenBy(candidate => candidate.IsVirtual)
            .Select(candidate => candidate.Address)
            .FirstOrDefault();
    }

    public IPAddress? FindAddress()
    {
        try
        {
            return Choose(ListCandidates());
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private static bool IsLanAddress(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
        {
            return false;
        }

        var bytes = address.GetAddressBytes();

        // 169.254.x.x is what an adapter picks when nothing gave it an address.
        return !(bytes[0] == 169 && bytes[1] == 254);
    }

    private static IEnumerable<LanAddressCandidate> ListCandidates()
    {
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (networkInterface.OperationalStatus != OperationalStatus.Up
                || networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            var properties = networkInterface.GetIPProperties();
            var hasGateway = properties.GatewayAddresses.Any(gateway =>
                gateway.Address.AddressFamily == AddressFamily.InterNetwork
                && !gateway.Address.Equals(IPAddress.Any));
            var name = $"{networkInterface.Name} {networkInterface.Description}";
            var isVirtual = VirtualAdapterNames.Any(virtualName =>
                name.Contains(virtualName, StringComparison.OrdinalIgnoreCase));

            foreach (var unicast in properties.UnicastAddresses)
            {
                yield return new LanAddressCandidate(unicast.Address, hasGateway, isVirtual);
            }
        }
    }
}
