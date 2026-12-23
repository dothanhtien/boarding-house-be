namespace BoardingHouse.Application.DTOs.Auth;

public record ResetPasswordRequest
{
    public required string Token { get; init; }
    public string Password { get; init; } = string.Empty;
    public string PasswordConfirmation { get; init; } = string.Empty;
}
