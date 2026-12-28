namespace BoardingHouse.Application.DTOs.Auth;

public record ResendVerificationEmailRequest
{
    public required string Email { get; init; }
}
