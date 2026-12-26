namespace BoardingHouse.Domain.Identity;

public enum RevokedReason
{
    Rotation,
    Logout,
    Suspicious,
    PasswordChanged,
    PasswordReset,
    AccountDeactivated
}
