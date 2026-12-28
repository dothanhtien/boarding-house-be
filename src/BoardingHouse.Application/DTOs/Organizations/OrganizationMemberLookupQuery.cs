using BoardingHouse.Application.DTOs.Users;

namespace BoardingHouse.Application.DTOs.Organizations;

public record OrganizationMemberLookupQuery : IPhoneOrEmailLookup
{
    public string? Phone { get; init; }
    public string? Email { get; init; }
}
