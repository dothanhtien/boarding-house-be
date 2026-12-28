using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Application.DTOs.TenantPortal;

public record MyLeaseListQuery : PageRequest
{
    public LeaseStatus? Status { get; init; }
}
