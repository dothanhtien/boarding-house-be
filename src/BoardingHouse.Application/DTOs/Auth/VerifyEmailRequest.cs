namespace BoardingHouse.Application.DTOs.Auth;

public record VerifyEmailRequest
{
    public required string Token { get; init; }
}
