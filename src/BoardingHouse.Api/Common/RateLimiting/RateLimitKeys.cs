using System.Net;
using System.Net.Sockets;
using BoardingHouse.Application.Common.CurrentUser;

namespace BoardingHouse.Api.Common.RateLimiting;

public static class RateLimitKeys
{
    private const int Ipv6NetworkBytes = 8;

    public static string ForUserOrAddress(HttpContext context)
    {
        var user = context.RequestServices.GetRequiredService<ICurrentUserAccessor>().User;
        return user is null ? ForAddress(context.Connection.RemoteIpAddress) : $"user:{user.Id}";
    }

    public static string ForAddress(IPAddress? address)
    {
        if (address is null)
        {
            return "ip:unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return $"ip:{address}";
        }

        // One client owns a whole /64 and could switch address on every request
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, Ipv6NetworkBytes, bytes.Length - Ipv6NetworkBytes);
        return $"ip:{new IPAddress(bytes)}/64";
    }
}
