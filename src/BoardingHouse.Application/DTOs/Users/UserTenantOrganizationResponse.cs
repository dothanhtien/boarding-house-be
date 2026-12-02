namespace BoardingHouse.Application.DTOs.Users;

public record UserTenantOrganizationResponse
{
    public required Guid OrganizationId { get; init; }
    public required string OrganizationName { get; init; }
    public required bool HasActiveLease { get; init; }
}
