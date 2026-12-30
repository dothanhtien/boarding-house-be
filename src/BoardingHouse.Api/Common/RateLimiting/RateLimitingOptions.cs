using System.ComponentModel.DataAnnotations;

namespace BoardingHouse.Api.Common.RateLimiting;

public class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(1);

    [Range(1, int.MaxValue)]
    public int RequestsPerUser { get; init; } = 300;

    [Range(1, int.MaxValue)]
    public int AnonymousRequestsPerIp { get; init; } = 300;

    // Not stricter: a whole house may share one address, and wrong passwords have their own limits (LoginLimits)
    [Range(1, int.MaxValue)]
    public int AuthRequestsPerIp { get; init; } = 20;

    [Range(1, int.MaxValue)]
    public int OnlinePaymentRequestsPerUser { get; init; } = 10;
}
