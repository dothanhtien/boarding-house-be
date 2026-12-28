using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.DTOs.DepositReturns;

public record DepositReturnListQuery : ListQuery
{
    public Guid? OrganizationId { get; init; }
    public Guid? PropertyId { get; init; }
    public Guid? LeaseId { get; init; }
    public DepositReturnStatus? Status { get; init; }
}
