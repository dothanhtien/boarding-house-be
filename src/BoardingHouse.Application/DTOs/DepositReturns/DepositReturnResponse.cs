using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.DTOs.DepositReturns;

public record DepositReturnResponse
{
    public required Guid Id { get; init; }
    public required Guid OrganizationId { get; init; }
    public required Guid PropertyId { get; init; }
    public required string PropertyName { get; init; }
    public required Guid RoomId { get; init; }
    public required string RoomNumber { get; init; }
    public required Guid LeaseId { get; init; }
    public required string LeaseCode { get; init; }
    public required DepositReturnStatus Status { get; init; }
    public required decimal DepositOriginal { get; init; }
    public required decimal DeductionAmount { get; init; }
    public string? DeductionReason { get; init; }
    public decimal? ReturnedAmount { get; init; }
    public DateOnly? ReturnedAt { get; init; }
    public Guid? ProcessedBy { get; init; }
    public Guid? PaymentId { get; init; }
    public PaymentMethod? PaymentMethod { get; init; }
    public string? TransactionReference { get; init; }
    public string? Note { get; init; }
    public required Guid CreatedBy { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}
