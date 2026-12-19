using System.Net;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services.EmailVerification;

public static class EmailVerificationTemplates
{
    public const string VerificationSubject = "Verify your email address";
    public const string ConfirmationSubject = "Confirm your email address";

    public static string BuildLink(string linkUrl, string token) =>
        $"{linkUrl}{(linkUrl.Contains('?') ? '&' : '?')}token={Uri.EscapeDataString(token)}";

    public static OutgoingEmail Build(VerificationEmail email, string link) => email.Kind switch
    {
        MessageKind.EmailVerification => new OutgoingEmail(email.Address, VerificationSubject, Body(
            "Confirm that this is your email address to finish creating your Boarding House account.",
            "Verify email address",
            link,
            "If you did not create an account, ignore this email.")),
        MessageKind.EmailConfirmation => new OutgoingEmail(email.Address, ConfirmationSubject, Body(
            "A Boarding House account was created for you with this email address. Confirm that it is yours so that "
                + "invoices and notices reach you.",
            "Confirm email address",
            link,
            "If you do not know about this account, ignore this email.")),
        _ => throw new ArgumentOutOfRangeException(nameof(email), email.Kind, "Not a verification email")
    };

    private static string Body(string intro, string button, string link, string ignore)
    {
        var href = WebUtility.HtmlEncode(link);
        return $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family: Arial, sans-serif; color: #1f2937; line-height: 1.5;">
              <p>Hello,</p>
              <p>{WebUtility.HtmlEncode(intro)}</p>
              <p><a href="{href}" style="display: inline-block; padding: 10px 20px; background: #2563eb; color: #ffffff; text-decoration: none; border-radius: 6px;">{WebUtility.HtmlEncode(button)}</a></p>
              <p>If the button does not work, open this link:<br><a href="{href}">{href}</a></p>
              <p>The link expires in 24 hours and works once. {WebUtility.HtmlEncode(ignore)}</p>
            </body>
            </html>
            """;
    }
}
