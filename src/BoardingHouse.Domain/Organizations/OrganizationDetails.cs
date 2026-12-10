using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Organizations;

public sealed record OrganizationDetails(
    string Name,
    string? TaxCode,
    PhoneNumber? Phone,
    EmailAddress? Email,
    string? Province,
    string? District,
    string? Ward,
    string? Address,
    bool IsActive);
