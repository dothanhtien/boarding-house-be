namespace BoardingHouse.Application.Services.Email;

public sealed record OutgoingEmail(string To, string Subject, string HtmlBody)
{
    /// <summary>Set when the mail was redirected away from this address (<c>Email:RedirectAllTo</c>).</summary>
    public string? OriginalRecipient { get; init; }
}
