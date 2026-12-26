using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Application.DTOs.Tenants;

public record TenantStayResponse
{
    public required Guid LeaseTenantId { get; init; }
    public required Guid LeaseId { get; init; }
    public required string LeaseCode { get; init; }
    public required LeaseStatus LeaseStatus { get; init; }
    public required Guid OrganizationId { get; init; }
    public required Guid PropertyId { get; init; }
    public required string PropertyName { get; init; }
    public required Guid RoomId { get; init; }
    public required string RoomNumber { get; init; }
    public required bool IsRepresentative { get; init; }
    public required DateOnly JoinedDate { get; init; }
    public DateOnly? LeftDate { get; init; }
}
