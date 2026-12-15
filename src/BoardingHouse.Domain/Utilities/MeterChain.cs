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

    public BilledLeaseResolution Resolve(UtilityReadingType type, DateOnly readOn, Guid? moveOutLeaseId)
    {
        var segmentStart = Latest?.ReadOn ?? FirstSegmentStart(readOn);

        var unsettled = ClosedLeases
            .Where(l => l.ClosedOn is { } closedOn
                && l.StartDate <= readOn
                && (closedOn > segmentStart || (closedOn == segmentStart && Latest?.BilledLeaseId != l.Id))
                && !MovedOutLeaseIds.Contains(l.Id))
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

                return unsettled[0].Id == moveOutLeaseId
                    ? BilledLeaseResolution.Billed(moveOutLeaseId)
                    : BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, unsettled[0]);

            case UtilityReadingType.MoveIn:
                if (unsettled.Count > 0)
                {
                    return BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, unsettled[0]);
                }

                return ActiveLease is not null && Latest?.BilledLeaseId == ActiveLease.Id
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

    private static DateOnly FirstSegmentStart(DateOnly readOn) => BillingMonth.Of(readOn).AddMonths(-1).FirstDay;
}
