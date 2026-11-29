using System.Net;

namespace Jukebox.Launcher.Network;

// HasGateway marks the adapter that carries the computer's internet traffic,
// which is almost always the one other devices share a network with.
public sealed record LanAddressCandidate(IPAddress Address, bool HasGateway, bool IsVirtual);
