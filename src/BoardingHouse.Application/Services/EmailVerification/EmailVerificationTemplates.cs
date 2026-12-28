using BoardingHouse.Application.Services.Email;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services.EmailVerification;

public static class EmailVerificationTemplates
{
    public const string VerificationSubject = "Verify your email address";
    public const string ConfirmationSubject = "Confirm your email address";

    public static OutgoingEmail Build(VerificationEmail email, string link) => email.Kind switch
    {
        MessageKind.EmailVerification => new OutgoingEmail(email.Address, VerificationSubject, EmailLinkLayout.Body(
            "Confirm that this is your email address to finish creating your Boarding House account.",
            "Verify email address",
            link,
            Footer("If you did not create an account, ignore this email."))),
        MessageKind.EmailConfirmation => new OutgoingEmail(email.Address, ConfirmationSubject, EmailLinkLayout.Body(
            "A Boarding House account was created for you with this email address. Confirm that it is yours so that "
                + "invoices and notices reach you.",
            "Confirm email address",
            link,
            Footer("If you do not know about this account, ignore this email."))),
        _ => throw new ArgumentOutOfRangeException(nameof(email), email.Kind, "Not a verification email")
    };

    private static string Footer(string ignore) => $"The link expires in 24 hours and works once. {ignore}";
}
