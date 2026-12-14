namespace BoardingHouse.Application.Repositories;

public interface IOrganizationMemberRepository
{
    Task<List<(Guid OrganizationId, Guid RoleId)>> GetActiveMembershipsByUserIdAsync(
        Guid userId, CancellationToken cancellationToken = default);
    Task<bool> IsActiveMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default);
}
