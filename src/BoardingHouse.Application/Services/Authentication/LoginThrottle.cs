using System.Security.Cryptography;
using System.Text;
using BoardingHouse.Application.Services.Throttling;
using Microsoft.Extensions.Options;

namespace BoardingHouse.Application.Services.Authentication;

// Refuses even the right password once a limit is reached, or the answer would tell a guesser it found it;
// identifiers with and without an account count the same, so a refusal does not tell who is registered
public sealed class LoginThrottle(IAttemptLimiter attemptLimiter, IOptions<AuthOptions> options)
{
    public static string UserIdentifier(Guid userId) => $"user:{userId}";

    // Counted as a failure up front, so parallel guesses cannot all pass; SucceededAsync takes it back
    public Task<AttemptResult> TryBeginAsync(string identifier, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var limits = options.Value.LoginLimits;
        var hash = Hash(identifier);
        List<AttemptLimit> counters =
        [
            new(IdentifierFromIpKey(hash, ipAddress), limits.FailuresPerIdentifierFromIp, limits.Window, IdentifierGroup(hash)),
            new(IdentifierKey(hash), limits.FailuresPerIdentifier, limits.Window, IdentifierGroup(hash))
        ];

        if (ipAddress is not null)
        {
            counters.Add(new AttemptLimit(IpKey(ipAddress), limits.FailuresPerIp, limits.Window));
        }

        return attemptLimiter.TryAcquireAsync(counters, cancellationToken);
    }

    // Gives back this attempt only: the failures of others stay on the identifier and on a shared IP (office, NAT)
    public async Task SucceededAsync(string identifier, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var hash = Hash(identifier);
        await Task.WhenAll(
            attemptLimiter.ResetAsync(IdentifierFromIpKey(hash, ipAddress), cancellationToken),
            attemptLimiter.ReleaseAsync(IdentifierKey(hash), cancellationToken),
            ipAddress is null ? Task.CompletedTask : attemptLimiter.ReleaseAsync(IpKey(ipAddress), cancellationToken));
    }

    // The IP counters stay: they also count failures on other identifiers
    public Task ResetAsync(string identifier, CancellationToken cancellationToken = default) =>
        attemptLimiter.ResetGroupAsync(IdentifierGroup(Hash(identifier)), cancellationToken);

    private static string IpKey(string ipAddress) => $"login:ip:{ipAddress}";

    private static string IdentifierKey(string hash) => $"login:identifier:{hash}";

    private static string IdentifierFromIpKey(string hash, string? ipAddress) => $"login:identifier:{hash}:ip:{ipAddress}";

    private static string IdentifierGroup(string hash) => $"login:{hash}";

    private static string Hash(string identifier) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identifier.ToLowerInvariant())));
}
