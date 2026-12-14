using System.Net;
using System.Net.Sockets;

namespace Tabormat.Application.Services;

/// <summary>
/// Síť klienta pro rate limit auth endpointů a pro zámek přihlášení (<see cref="LoginLockout"/>): IPv4 adresa,
/// u IPv6 jen /64 prefix (klient obvykle ovládá celou /64, rotace adres v ní limit ani zámek neobejde).
/// </summary>
public static class ClientNetwork
{
    /// <summary>Klíč sítě pro klienta bez známé adresy (všichni takoví klienti sdílí jeden klíč).</summary>
    public const string Unknown = "unknown";

    public static string PartitionKey(IPAddress? address)
    {
        if (address is null)
        {
            return Unknown;
        }
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}
