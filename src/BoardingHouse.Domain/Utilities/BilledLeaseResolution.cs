using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Domain.Utilities;

public sealed record BilledLeaseResolution(Guid? BilledLeaseId, UtilityReadingIssue? Issue, Lease? PendingMoveOutLease)
{
    public static BilledLeaseResolution Billed(Guid? leaseId) => new(leaseId, null, null);

    public static BilledLeaseResolution Fail(UtilityReadingIssue issue, Lease? pendingMoveOutLease = null) =>
        new(null, issue, pendingMoveOutLease);
}
