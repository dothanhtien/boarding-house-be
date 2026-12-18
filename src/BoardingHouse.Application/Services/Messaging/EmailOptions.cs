namespace BoardingHouse.Application.Services.Messaging;

public class EmailOptions
{
    public const string SectionName = "Email";

    public EmailMode Mode { get; init; } = EmailMode.Disabled;

    public string From { get; init; } = "";

    public string FromName { get; init; } = "Boarding House";

    /// <summary>Development only: every mail goes to this address instead of its recipient.</summary>
    public string? RedirectAllTo { get; init; }

    public bool IsRedirecting => !string.IsNullOrWhiteSpace(RedirectAllTo);
}
