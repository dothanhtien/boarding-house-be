using System.Security.Cryptography;
using System.Text;
using BoardingHouse.Application.Services.Throttling;

namespace BoardingHouse.Application.Services.Email;

// Counts addresses with and without an account the same: a refusal must not tell who is registered
public sealed class EmailLinkThrottle(IAttemptLimiter attemptLimiter)
{
    public static readonly TimeSpan IpWindow = TimeSpan.FromHours(1);
    public static readonly TimeSpan DailyWindow = TimeSpan.FromHours(24);

    public Task<AttemptResult> TryAcquireAsync(
        string purpose, EmailLinkLimits limits, string email, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var address = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(email)));
        List<AttemptLimit> counters =
        [
            new($"{purpose}:cooldown:{address}", 1, limits.ResendCooldown),
            new($"{purpose}:daily:{address}", limits.DailyPerEmail, DailyWindow)
        ];

        if (ipAddress is not null)
        {
            counters.Add(new AttemptLimit($"{purpose}:ip:{ipAddress}", limits.HourlyPerIp, IpWindow));
        }

        return attemptLimiter.TryAcquireAsync(counters, cancellationToken);
    }
}
