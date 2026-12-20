using BoardingHouse.Application.DTOs.Users;

namespace BoardingHouse.Application.DTOs.Tenants;

public record TenantLookupQuery : IPhoneOrEmailLookup
{
    public string? Phone { get; init; }
    public string? Email { get; init; }
}
