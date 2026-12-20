namespace BoardingHouse.Application.DTOs.Users;

/// <summary>A query that finds one user by an exact phone number or email address.</summary>
public interface IPhoneOrEmailLookup
{
    string? Phone { get; }
    string? Email { get; }
}
