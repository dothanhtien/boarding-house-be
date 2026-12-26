namespace BoardingHouse.Application.Services.Messaging;

public enum MessageDeliveryOutcome
{
    /// <summary>Handed to the provider, or simulated in <c>DryRun</c>.</summary>
    Sent,
    Failed,

    /// <summary>The provider refuses every message for now: trying the next one is pointless.</summary>
    QuotaExceeded,

    /// <summary>The channel is off: nothing was sent or logged, the caller may try again later.</summary>
    Disabled
}

public sealed record MessageDeliveryResult(MessageDeliveryOutcome Outcome, string? Error = null)
{
    public static readonly MessageDeliveryResult Sent = new(MessageDeliveryOutcome.Sent);
    public static readonly MessageDeliveryResult Disabled = new(MessageDeliveryOutcome.Disabled);

    public static MessageDeliveryResult Failed(string error) => new(MessageDeliveryOutcome.Failed, error);

    public static MessageDeliveryResult QuotaExceeded(string error) => new(MessageDeliveryOutcome.QuotaExceeded, error);
}
