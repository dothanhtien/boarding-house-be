namespace BoardingHouse.Application.Services.Messaging;

public enum MessageDeliveryOutcome
{
    /// <summary>Handed to the provider, or simulated in <c>DryRun</c>.</summary>
    Sent,
    Failed,

    /// <summary>No message can go out for now, whatever it is: wait for <c>RetryAfter</c>.</summary>
    ProviderUnavailable,

    /// <summary>The channel is off: nothing was sent or logged, the caller may try again later.</summary>
    Disabled
}

public sealed record MessageDeliveryResult(MessageDeliveryOutcome Outcome, string? Error = null, TimeSpan? RetryAfter = null)
{
    public static readonly MessageDeliveryResult Sent = new(MessageDeliveryOutcome.Sent);
    public static readonly MessageDeliveryResult Disabled = new(MessageDeliveryOutcome.Disabled);

    public static MessageDeliveryResult Failed(string error) => new(MessageDeliveryOutcome.Failed, error);

    public static MessageDeliveryResult ProviderUnavailable(string error, TimeSpan retryAfter) =>
        new(MessageDeliveryOutcome.ProviderUnavailable, error, retryAfter);
}
