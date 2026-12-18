namespace BoardingHouse.Application.Services.Throttling;

public readonly record struct AttemptResult(bool Allowed, TimeSpan RetryAfter)
{
    public static AttemptResult Allow { get; } = new(true, TimeSpan.Zero);

    public static AttemptResult Reject(TimeSpan retryAfter) => new(false, retryAfter);
}
