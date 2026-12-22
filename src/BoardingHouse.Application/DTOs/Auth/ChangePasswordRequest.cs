namespace BoardingHouse.Application.DTOs.Auth;

public record ChangePasswordRequest
{
    public string CurrentPassword { get; init; } = string.Empty;
    public string NewPassword { get; init; } = string.Empty;
    public string NewPasswordConfirmation { get; init; } = string.Empty;
}
