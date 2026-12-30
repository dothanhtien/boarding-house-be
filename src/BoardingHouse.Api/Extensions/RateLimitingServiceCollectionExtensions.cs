using System.Threading.RateLimiting;
using BoardingHouse.Api.Common.RateLimiting;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace BoardingHouse.Api.Extensions;

public static class RateLimitingServiceCollectionExtensions
{
    public static IServiceCollection AddRequestRateLimiting(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.Window > TimeSpan.Zero, "RateLimiting:Window must be positive")
            .ValidateOnStart();

        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitingOptions>>((limiter, options) =>
        {
            var limits = options.Value;

            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var isSignedIn = context.RequestServices.GetRequiredService<ICurrentUserAccessor>().User is not null;
                return TokenBucket(
                    RateLimitKeys.ForUserOrAddress(context),
                    isSignedIn ? limits.RequestsPerUser : limits.AnonymousRequestsPerIp,
                    limits.Window);
            });

            limiter.AddPolicy(RateLimitPolicies.Auth, context => TokenBucket(
                RateLimitKeys.ForAddress(context.Connection.RemoteIpAddress), limits.AuthRequestsPerIp, limits.Window));

            limiter.AddPolicy(RateLimitPolicies.OnlinePayment, context => TokenBucket(
                RateLimitKeys.ForUserOrAddress(context), limits.OnlinePaymentRequestsPerUser, limits.Window));

            limiter.OnRejected = (context, _) => throw new AppTooManyRequestsException(
                "Too many requests. Please try again later",
                context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : limits.Window);
        });

        return services;
    }

    // A fixed window would always report its whole length as Retry-After
    private static RateLimitPartition<string> TokenBucket(string key, int permitLimit, TimeSpan window) =>
        RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = permitLimit,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromTicks(Math.Max(1, window.Ticks / permitLimit)),
            QueueLimit = 0
        });
}
