using System.Security.Cryptography;
using System.Text;
using BoardingHouse.Application.Services.Throttling;
using Microsoft.Extensions.Options;

namespace BoardingHouse.Application.Services.Authentication;

/// <summary>
/// Counts failed password checks per identifier (email, phone, or <see cref="UserIdentifier"/>) and per IP: once
/// either limit is reached, the check is refused, even with the right password, until the window ends. Identifiers
/// with and without an account count the same, so a refusal says nothing about who is registered.
/// </summary>
public sealed class LoginThrottle(IAttemptLimiter attemptLimiter, IOptions<AuthOptions> options)
{
    public static string UserIdentifier(Guid userId) => $"user:{userId}";

    public async Task<AttemptResult> CheckAsync(string identifier, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var limit = options.Value.LoginLimits;

        if (ipAddress is not null)
        {
            var ip = await attemptLimiter.CheckAsync(IpKey(ipAddress), limit.FailuresPerIp, cancellationToken);
            if (!ip.Allowed)
            {
                return ip;
            }
        }

        return await attemptLimiter.CheckAsync(IdentifierKey(identifier), limit.FailuresPerIdentifier, cancellationToken);
    }

    public async Task RecordFailureAsync(string identifier, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var window = options.Value.LoginLimits.Window;

        if (ipAddress is not null)
        {
            await attemptLimiter.RecordAsync(IpKey(ipAddress), window, cancellationToken);
        }

        await attemptLimiter.RecordAsync(IdentifierKey(identifier), window, cancellationToken);
    }

    // The identifier only: an IP shared by many people (office, carrier NAT) keeps the failures of the others
    public Task ResetAsync(string identifier, CancellationToken cancellationToken = default) =>
        attemptLimiter.ResetAsync(IdentifierKey(identifier), cancellationToken);

    private static string IpKey(string ipAddress) => $"login:ip:{ipAddress}";

    private static string IdentifierKey(string identifier) =>
        $"login:identifier:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identifier.ToLowerInvariant())))}";
}
