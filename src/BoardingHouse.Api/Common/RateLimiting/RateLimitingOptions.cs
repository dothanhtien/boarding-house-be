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
}
