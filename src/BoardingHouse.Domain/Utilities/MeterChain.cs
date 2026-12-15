using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Domain.Utilities;

public sealed record MeterChain(
    UtilityReading? Latest,
    Lease? ActiveLease,
    IReadOnlyCollection<Lease> ClosedLeases,
    IReadOnlySet<Guid> MovedOutLeaseIds)
{
    public static DateOnly ClosedLeasesSince(IEnumerable<UtilityReading> latestReadings, DateOnly readOn) =>
        latestReadings.Select(r => r.ReadOn).Append(FirstSegmentStart(readOn)).Min();

    // InvoiceCalculator (MonthAfterEnd) invoices a lease up to the month after its last day of stay. Never before the
    // latest reading, or a lease closed after it could never be moved out
    public static DateOnly MoveOutDeadline(Lease lease, UtilityReading? latest)
    {
        var lastBillable = BillingMonth.Of(lease.LastDayOfStay!.Value).AddMonths(1).LastDay;
        return latest is not null && latest.ReadOn > lastBillable ? latest.ReadOn : lastBillable;
    }

    public BilledLeaseResolution Resolve(UtilityReadingType type, DateOnly readOn, Guid? moveOutLeaseId)
    {
        var segmentStart = Latest?.ReadOn ?? FirstSegmentStart(readOn);

        var unsettled = ClosedLeases
            .Where(l => l.ClosedOn is { } closedOn
                && l.StartDate <= readOn
                && (closedOn > segmentStart || (closedOn == segmentStart && Latest?.BilledLeaseId != l.Id))
                && !MovedOutLeaseIds.Contains(l.Id)
                && !IsRenewedWithoutGap(l))
            .OrderBy(l => l.ClosedOn)
            .ThenBy(l => l.Id)
            .ToList();

        switch (type)
        {
            case UtilityReadingType.MoveOut:
                if (unsettled.All(l => l.Id != moveOutLeaseId))
                {
                    return BilledLeaseResolution.Fail(UtilityReadingIssue.LeaseNotOpenOnMeter);
                }

                if (unsettled[0].Id != moveOutLeaseId)
                {
                    return BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, unsettled[0]);
                }

                return readOn > MoveOutDeadline(unsettled[0], Latest)
                    ? BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutTooLate, unsettled[0])
                    : BilledLeaseResolution.Billed(moveOutLeaseId);

            case UtilityReadingType.MoveIn:
                if (unsettled.Count > 0)
                {
                    return BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, unsettled[0]);
                }

                return ActiveLease is not null && IsBilledOnMeter(ActiveLease)
                    ? BilledLeaseResolution.Fail(UtilityReadingIssue.AlreadyMovedIn)
                    : BilledLeaseResolution.Billed(null);

            default:
                List<Lease> candidates = ActiveLease is null ? unsettled : [.. unsettled, ActiveLease];
                return candidates.Count switch
                {
                    0 => BilledLeaseResolution.Billed(null),
                    1 => BilledLeaseResolution.Billed(candidates[0].Id),
                    _ => BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, unsettled[0])
                };
        }
    }

    // After a gap the room may have stood empty: that segment is not the renewal's to pay
    private bool IsRenewedWithoutGap(Lease closed) =>
        ClosedLeases.Append(ActiveLease)
            .OfType<Lease>()
            .Any(r => r.PreviousLeaseId == closed.Id && r.StartDate <= closed.ClosedOn!.Value.AddDays(1));

    private bool IsBilledOnMeter(Lease lease) =>
        Latest?.BilledLeaseId is { } billedLeaseId
        && (billedLeaseId == lease.Id
            || (billedLeaseId == lease.PreviousLeaseId
                && Latest.Type != UtilityReadingType.MoveOut
                && ClosedLeases.Any(l => l.Id == billedLeaseId && IsRenewedWithoutGap(l))));

    private static DateOnly FirstSegmentStart(DateOnly readOn) => BillingMonth.Of(readOn).AddMonths(-1).FirstDay;
}
