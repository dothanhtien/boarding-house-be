using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Leasing;

// Kept apart from notifications, which are purged
public class LeaseExpiryNotice : Entity, IAggregateRoot
{
    public const int FirstMilestone = 30;
    public const int LastMilestone = 7;

    public Guid LeaseId { get; private set; }
    public DateOnly EndDate { get; private set; }
    public int DaysBefore { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private LeaseExpiryNotice() { }

    public static LeaseExpiryNotice Record(Guid leaseId, DateOnly endDate, int daysBefore, DateTimeOffset now) => new()
    {
        LeaseId = leaseId,
        EndDate = endDate,
        DaysBefore = daysBefore,
        CreatedAt = now
    };

    public static int? MilestoneFor(DateOnly endDate, DateOnly today) => (endDate.DayNumber - today.DayNumber) switch
    {
        < 0 => null,
        <= LastMilestone => LastMilestone,
        <= FirstMilestone => FirstMilestone,
        _ => null
    };
}
