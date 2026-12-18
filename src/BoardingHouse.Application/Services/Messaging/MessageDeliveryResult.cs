namespace BoardingHouse.Application.Services.Messaging;

public enum MessageDeliveryResult
{
    /// <summary>Handed to the provider, or simulated in <c>DryRun</c>.</summary>
    Sent,
    Failed,

    /// <summary>The channel is off: nothing was sent or logged, the caller may try again later.</summary>
    Disabled
}
