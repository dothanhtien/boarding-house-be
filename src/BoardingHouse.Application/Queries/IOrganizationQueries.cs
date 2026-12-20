using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Organizations;

namespace BoardingHouse.Application.Queries;

public interface IOrganizationQueries
{
    Task<PagedResult<OrganizationResponse>> SearchAsync(OrganizationListQuery query, CancellationToken cancellationToken = default);

    Task<OrganizationResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<OrganizationSettingsResponse?> GetSettingsAsync(Guid organizationId, CancellationToken cancellationToken = default);

    Task<PagedResult<OrganizationMemberResponse>> SearchMembersAsync(
        Guid organizationId, OrganizationMemberListQuery query, CancellationToken cancellationToken = default);

    Task<OrganizationMemberCandidateResponse?> FindMemberCandidateAsync(
        Guid organizationId, string? phone, string? email, CancellationToken cancellationToken = default);
}
