using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Identity;

public sealed record TenantProfileDetails(
    IdentityType? IdentityType,
    string? IdentityNumber,
    DateOnly? IdentityIssuedDate,
    string? IdentityIssuedPlace,
    DateOnly? IdentityExpiryDate,
    DateOnly? DateOfBirth,
    Gender? Gender,
    string? PermanentAddress,
    string? EmergencyContactName,
    PhoneNumber? EmergencyContactPhone)
{
    public static readonly TenantProfileDetails Empty = new(null, null, null, null, null, null, null, null, null, null);
}
