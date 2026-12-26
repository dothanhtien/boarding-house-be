namespace BoardingHouse.Domain.Messaging;

public enum MessageKind
{
    EmailVerification,
    EmailConfirmation,
    PasswordReset,
    Notification
}
