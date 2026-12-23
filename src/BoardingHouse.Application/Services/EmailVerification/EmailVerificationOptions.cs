using BoardingHouse.Application.Services.Email;

namespace BoardingHouse.Application.Services.EmailVerification;

public class EmailVerificationOptions
{
    public const string SectionName = "EmailVerification";

    /// <summary>The frontend page that verifies the email; the API appends <c>?token=...</c>.</summary>
    public string LinkUrl { get; init; } = "";

    public EmailLinkLimits Limits { get; init; } = new();

    public TimeSpan UnverifiedAccountRetention { get; init; } = TimeSpan.FromDays(7);
}
