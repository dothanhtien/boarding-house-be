using BoardingHouse.Application.Common.Listing;

namespace BoardingHouse.Application.DTOs.Tenants;

public record TenantListQuery : PageRequest
{
    public Guid? OrganizationId { get; init; }
    public Guid? PropertyId { get; init; }
    public TenantStayStatus? Status { get; init; }
    public string? Search { get; init; }
    public string? SortBy { get; init; }
    public SortOrder SortOrder { get; init; } = SortOrder.Asc;
}
