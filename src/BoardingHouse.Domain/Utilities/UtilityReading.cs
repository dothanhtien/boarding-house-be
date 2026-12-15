using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Domain.Utilities;

public class UtilityReading : Entity, ISoftDeletable, IAggregateRoot
{
    public const string LeaseNotOpenOnMeterMessage =
        "The lease is not a closed lease of this room that is still waiting for its final reading";
    public const string AlreadyMovedInMessage = "The room's active lease is already billed on this meter";

    public Guid RoomId { get; private set; }
    public Room? Room { get; private set; }

    public Guid ServiceId { get; private set; }
    public UtilityService? Service { get; private set; }

    public DateOnly ReadOn { get; private set; }

    public UtilityReadingType Type { get; private set; }

    // Periodic only: the month whose invoice bills it
    public BillingMonth? ReadingMonth { get; private set; }

    public Guid? BilledLeaseId { get; private set; }
    public Lease? BilledLease { get; private set; }

    public decimal? PreviousValue { get; private set; }
    public decimal CurrentValue { get; private set; }

    public decimal? Consumption { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedBy { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }
    public Guid? DeletedBy { get; private set; }

    public bool IsDeleted => DeletedAt.HasValue;

    private UtilityReading() { }

    public static string MoveOutMissingMessage(string leaseCode) => $"Record the move-out reading of lease {leaseCode} first";

    public static string MoveOutTooLateMessage(string leaseCode, DateOnly deadline) =>
        $"The move-out reading of lease {leaseCode} must be read on or before {deadline:yyyy-MM-dd}";

    public static UtilityReading Record(
        Guid roomId,
        Guid serviceId,
        UtilityReadingType type,
        DateOnly readOn,
        BillingMonth? readingMonth,
        UtilityReading? latest,
        BillingMonth? latestPeriodicMonth,
        BilledLeaseResolution billing,
        decimal? initialPreviousValue,
        decimal currentValue,
        DateTimeOffset now,
        Guid createdBy)
    {
        if ((type == UtilityReadingType.Periodic) != readingMonth.HasValue)
        {
            throw new InvalidOperationException("A periodic reading needs its month; a move-in / move-out reading has none");
        }

        if (readingMonth is { } month && latestPeriodicMonth >= month)
        {
            throw new DomainException(latestPeriodicMonth == month
                ? "A reading already exists for this month — delete it to enter it again"
                : $"A reading for a later month ({latestPeriodicMonth}) already exists");
        }

        if (latest is not null && latest.ReadOn > readOn)
        {
            throw new DomainException($"A later reading ({latest.ReadOn:yyyy-MM-dd}) already exists on this meter");
        }

        if (billing.Issue is { } issue)
        {
            throw new DomainException(issue switch
            {
                UtilityReadingIssue.MoveOutMissing => MoveOutMissingMessage(billing.PendingMoveOutLease!.LeaseCode),
                UtilityReadingIssue.MoveOutTooLate => MoveOutTooLateMessage(
                    billing.PendingMoveOutLease!.LeaseCode, MeterChain.MoveOutDeadline(billing.PendingMoveOutLease, latest)),
                UtilityReadingIssue.LeaseNotOpenOnMeter => LeaseNotOpenOnMeterMessage,
                _ => AlreadyMovedInMessage
            });
        }

        var previousValue = latest?.CurrentValue ?? initialPreviousValue;
        if (currentValue < previousValue)
        {
            throw new DomainException(
                $"CurrentValue must not be less than the previous reading ({previousValue})",
                field: nameof(CurrentValue));
        }

        return new UtilityReading
        {
            RoomId = roomId,
            ServiceId = serviceId,
            Type = type,
            ReadOn = readOn,
            ReadingMonth = readingMonth,
            BilledLeaseId = billing.BilledLeaseId,
            PreviousValue = previousValue,
            CurrentValue = currentValue,
            CreatedAt = now,
            CreatedBy = createdBy
        };
    }
}
