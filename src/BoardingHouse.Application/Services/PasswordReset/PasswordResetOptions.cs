using BoardingHouse.Application.Services.Email;

namespace BoardingHouse.Application.Services.PasswordReset;

public class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";

    /// <summary>The frontend page that sets the new password; the API appends <c>?token=...</c>.</summary>
    public string LinkUrl { get; init; } = "";

    public EmailLinkLimits Limits { get; init; } = new();
}
