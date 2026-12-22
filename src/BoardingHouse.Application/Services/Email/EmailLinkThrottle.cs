using System.Security.Cryptography;
using System.Text;
using BoardingHouse.Application.Services.Throttling;

namespace BoardingHouse.Application.Services.Email;

/// <summary>
/// Per-IP and per-address limits on mails that carry a link, one set of counters per <c>purpose</c> (email
/// verification, password reset). The same for addresses with and without an account, so a refusal says nothing about
/// who is registered.
/// </summary>
public sealed class EmailLinkThrottle(IAttemptLimiter attemptLimiter)
{
    public static readonly TimeSpan IpWindow = TimeSpan.FromHours(1);
    public static readonly TimeSpan DailyWindow = TimeSpan.FromHours(24);

    public async Task<AttemptResult> TryAcquireAsync(
        string purpose, EmailLinkLimits limits, string email, string? ipAddress, CancellationToken cancellationToken = default)
    {
        if (ipAddress is not null)
        {
            var ip = await attemptLimiter.TryAcquireAsync(
                $"{purpose}:ip:{ipAddress}", limits.HourlyPerIp, IpWindow, cancellationToken);
            if (!ip.Allowed)
            {
                return ip;
            }
        }

        var address = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(email)));

        var cooldown = await attemptLimiter.TryAcquireAsync(
            $"{purpose}:cooldown:{address}", 1, limits.ResendCooldown, cancellationToken);
        if (!cooldown.Allowed)
        {
            return cooldown;
        }

        return await attemptLimiter.TryAcquireAsync(
            $"{purpose}:daily:{address}", limits.DailyPerEmail, DailyWindow, cancellationToken);
    }
}
