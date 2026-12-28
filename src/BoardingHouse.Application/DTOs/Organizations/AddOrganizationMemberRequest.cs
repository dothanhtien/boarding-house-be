namespace BoardingHouse.Application.DTOs.Organizations;

public record AddOrganizationMemberRequest
{
    public required Guid UserId { get; init; }
    public Guid? RoleId { get; init; }
}
