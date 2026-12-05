namespace BoardingHouse.Application.DTOs.Users;

public record CreateUserRequest
{
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public required string FullName { get; init; }
    public required string Password { get; init; }
    public required string PasswordConfirmation { get; init; }
    public Guid? PlatformRoleId { get; init; }
}
