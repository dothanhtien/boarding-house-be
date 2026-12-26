using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;

namespace BoardingHouse.Application.Services;

public interface ITenantService
{
    Task<TenantLookupResponse> LookupAsync(TenantLookupQuery query, CancellationToken cancellationToken = default);

    Task<TenantResponse> CreateAsync(CreateTenantRequest request, CancellationToken cancellationToken = default);

    Task<PagedResult<TenantListItemResponse>> GetAllAsync(TenantListQuery query, CancellationToken cancellationToken = default);

    Task<TenantResponse> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<TenantProfileResponse> UpdateProfileAsync(Guid userId, UpdateTenantProfileRequest request, CancellationToken cancellationToken = default);
}
