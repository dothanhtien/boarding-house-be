namespace BoardingHouse.Application.Services.Messaging;

public enum EmailMode
{
    /// <summary>Nothing is sent or logged.</summary>
    Disabled,

    /// <summary>Every flow runs and is logged as <c>SIMULATED</c>, but no mail leaves the server.</summary>
    DryRun,

    Smtp
}
