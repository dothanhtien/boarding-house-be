using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.Throttling;

namespace BoardingHouse.Application.Services.EmailVerification;

/// <summary>
/// Per-IP and per-address limits on verification mails, shared by registration and resend. The same for addresses
/// with and without an account, so a refusal says nothing about who is registered.
/// </summary>
public sealed class EmailVerificationThrottle(IAttemptLimiter attemptLimiter, IOptions<EmailVerificationOptions> options)
{
    public static readonly TimeSpan IpWindow = TimeSpan.FromHours(1);
    public static readonly TimeSpan DailyWindow = TimeSpan.FromHours(24);

    public async Task<AttemptResult> TryAcquireAsync(
        string email, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var limits = options.Value.Limits;

        if (ipAddress is not null)
        {
            var ip = await attemptLimiter.TryAcquireAsync(
                $"email-verification:ip:{ipAddress}", limits.HourlyPerIp, IpWindow, cancellationToken);
            if (!ip.Allowed)
            {
                return ip;
            }
        }

        var address = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(email)));

        var cooldown = await attemptLimiter.TryAcquireAsync(
            $"email-verification:cooldown:{address}", 1, limits.ResendCooldown, cancellationToken);
        if (!cooldown.Allowed)
        {
            return cooldown;
        }

        return await attemptLimiter.TryAcquireAsync(
            $"email-verification:daily:{address}", limits.DailyPerEmail, DailyWindow, cancellationToken);
    }
}
