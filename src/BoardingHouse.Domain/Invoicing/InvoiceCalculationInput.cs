using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Domain.Invoicing;

public sealed record InvoiceCalculationInput
{
    // Tenants loaded
    public required Lease Lease { get; init; }
    public required Property Property { get; init; }
    public OrganizationSettings? Settings { get; init; }

    public required BillingMonth BillingMonth { get; init; }
    public required DateOnly Today { get; init; }

    // Every lease_utility_services row of the lease (active or not)
    public required IReadOnlyList<LeaseUtilityService> LeaseServices { get; init; }

    // The price-list entries of LeaseServices and UninvoicedReadings by id, soft-deleted ones included
    public required IReadOnlyDictionary<Guid, UtilityService> Services { get; init; }

    // Readings billed to the lease, not on a live invoice: periodic ones with ReadingMonth <= BillingMonth, and
    // move-out ones
    public required IReadOnlyList<UtilityReading> UninvoicedReadings { get; init; }

    // Every live reading of the lease's room for BillingMonth (any billed lease)
    public required IReadOnlyList<UtilityReading> MonthReadings { get; init; }

    // Live deposit lines of the lease and of every lease it renews
    public required decimal DepositBilledInChain { get; init; }
    public required bool HasInvoiceForMonth { get; init; }

    // Built with InvoiceLine.Custom
    public IReadOnlyList<InvoiceLine> CustomLines { get; init; } = [];
    public decimal DiscountAmount { get; init; }
}
