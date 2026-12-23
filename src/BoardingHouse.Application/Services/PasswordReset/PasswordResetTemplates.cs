using BoardingHouse.Application.Services.Email;

namespace BoardingHouse.Application.Services.PasswordReset;

public static class PasswordResetTemplates
{
    public const string Subject = "Reset your password";

    public static OutgoingEmail Build(string address, string linkUrl, string token) =>
        new(address, Subject, Body(EmailLinkLayout.BuildLink(linkUrl, token)));

    private static string Body(string link) => EmailLinkLayout.Body(
        "Someone asked to reset the password of the Boarding House account that uses this email address.",
        "Choose a new password",
        link,
        "The link expires in 1 hour and works once. If you did not ask for it, ignore this email: your password does not change.");
}
