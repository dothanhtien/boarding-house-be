using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Entities;

public class UtilityReadingTests
{
    private static readonly BillingMonth October = BillingMonth.Of(new DateOnly(2026, 10, 1));
    private static readonly DateTimeOffset Now = new(2026, 10, 30, 3, 0, 0, TimeSpan.Zero);
    private static readonly Guid RoomId = Guid.NewGuid();
    private static readonly Guid ServiceId = Guid.NewGuid();

    private static UtilityReading Record(
        BillingMonth month, DateOnly readOn, decimal currentValue, UtilityReading? latest = null, decimal? initial = null) =>
        UtilityReading.Record(
            RoomId, ServiceId, UtilityReadingType.Periodic, readOn, month, latest, latest?.ReadingMonth,
            BilledLeaseResolution.Billed(null), initial, currentValue, Now, SentinelActors.System);

    private static UtilityReading RecordMove(
        UtilityReadingType type, DateOnly readOn, decimal currentValue, UtilityReading? latest,
        BillingMonth? latestPeriodicMonth, BilledLeaseResolution billing) =>
        UtilityReading.Record(
            RoomId, ServiceId, type, readOn, readingMonth: null, latest, latestPeriodicMonth, billing,
            initialPreviousValue: null, currentValue, Now, SentinelActors.System);

    [Fact]
    public void Record_First_UsesInitialPreviousValue()
    {
        var reading = Record(October, new DateOnly(2026, 10, 30), 120, initial: 100);

        Assert.Equal((100m, 120m, October), (reading.PreviousValue, reading.CurrentValue, reading.ReadingMonth));
    }

    [Fact]
    public void Record_Next_ChainsFromLatest()
    {
        var latest = Record(October, new DateOnly(2026, 10, 30), 120);

        var next = Record(October.AddMonths(1), new DateOnly(2026, 11, 30), 150, latest, initial: 999);

        Assert.Equal(120, next.PreviousValue);
    }

    [Fact]
    public void Record_SameMonthAgain_Throws()
    {
        var latest = Record(October, new DateOnly(2026, 10, 30), 120);

        var ex = Assert.Throws<DomainException>(() => Record(October, new DateOnly(2026, 10, 31), 130, latest));

        Assert.Equal("A reading already exists for this month — delete it to enter it again", ex.Message);
    }

    [Fact]
    public void Record_EarlierMonth_Throws()
    {
        var latest = Record(October, new DateOnly(2026, 10, 30), 120);

        var ex = Assert.Throws<DomainException>(() => Record(October.AddMonths(-1), new DateOnly(2026, 10, 30), 130, latest));

        Assert.Equal("A reading for a later month (2026-10) already exists", ex.Message);
    }

    [Fact]
    public void Record_ReadOnGoesBack_Throws()
    {
        var latest = Record(October, new DateOnly(2026, 10, 30), 120);

        Assert.Throws<DomainException>(() => Record(October.AddMonths(1), new DateOnly(2026, 10, 29), 130, latest));
    }

    [Fact]
    public void Record_ValueGoesDown_ThrowsOnCurrentValue()
    {
        var latest = Record(October, new DateOnly(2026, 10, 30), 120);

        var ex = Assert.Throws<DomainException>(() => Record(October.AddMonths(1), new DateOnly(2026, 11, 30), 119, latest));

        Assert.Equal(nameof(UtilityReading.CurrentValue), ex.Field);
    }

    [Fact]
    public void Record_MoveOut_HasNoMonthAndBillsTheLease()
    {
        var latest = Record(October, new DateOnly(2026, 10, 30), 120);
        var leaseId = Guid.NewGuid();

        var reading = RecordMove(
            UtilityReadingType.MoveOut, new DateOnly(2026, 11, 15), 140, latest, October, BilledLeaseResolution.Billed(leaseId));

        Assert.Equal(
            (UtilityReadingType.MoveOut, (BillingMonth?)null, (Guid?)leaseId, (decimal?)120m),
            (reading.Type, reading.ReadingMonth, reading.BilledLeaseId, reading.PreviousValue));
    }

    [Fact]
    public void Record_Periodic_ChecksTheLatestPeriodicMonthNotTheLatestReading()
    {
        var periodic = Record(October, new DateOnly(2026, 10, 30), 120);
        var moveOut = RecordMove(
            UtilityReadingType.MoveOut, new DateOnly(2026, 11, 15), 140, periodic, October, BilledLeaseResolution.Billed(Guid.NewGuid()));

        var ex = Assert.Throws<DomainException>(() => UtilityReading.Record(
            RoomId, ServiceId, UtilityReadingType.Periodic, new DateOnly(2026, 11, 20), October, moveOut, October,
            BilledLeaseResolution.Billed(null), null, 150, Now, SentinelActors.System));

        Assert.Equal("A reading already exists for this month — delete it to enter it again", ex.Message);
    }

    [Fact]
    public void Record_MoveOutMissing_NamesTheLeaseToMoveOut()
    {
        var lease = TestLeases.Active(new DateOnly(2026, 1, 1));

        var ex = Assert.Throws<DomainException>(() => RecordMove(
            UtilityReadingType.MoveIn, new DateOnly(2026, 11, 15), 140, latest: null, latestPeriodicMonth: null,
            BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, lease)));

        Assert.Equal(UtilityReading.MoveOutMissingMessage(lease.LeaseCode), ex.Message);
    }

    [Fact]
    public void Record_MoveOutTooLate_NamesTheDeadline()
    {
        var lease = TestLeases.Active(new DateOnly(2026, 1, 1));
        TestLeases.Terminate(lease, new DateOnly(2026, 10, 15));

        var ex = Assert.Throws<DomainException>(() => RecordMove(
            UtilityReadingType.MoveOut, new DateOnly(2026, 12, 1), 140, latest: null, latestPeriodicMonth: null,
            BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutTooLate, lease)));

        Assert.Equal(UtilityReading.MoveOutTooLateMessage(lease.LeaseCode, new DateOnly(2026, 11, 30)), ex.Message);
    }

    [Fact]
    public void Record_LeaseNotOpenOnMeter_Throws()
    {
        var ex = Assert.Throws<DomainException>(() => RecordMove(
            UtilityReadingType.MoveOut, new DateOnly(2026, 11, 15), 140, latest: null, latestPeriodicMonth: null,
            BilledLeaseResolution.Fail(UtilityReadingIssue.LeaseNotOpenOnMeter)));

        Assert.Equal(UtilityReading.LeaseNotOpenOnMeterMessage, ex.Message);
    }

    [Fact]
    public void Record_MonthOnAMoveReading_IsAProgrammingError()
    {
        Assert.Throws<InvalidOperationException>(() => UtilityReading.Record(
            RoomId, ServiceId, UtilityReadingType.MoveIn, new DateOnly(2026, 11, 15), October, latest: null,
            latestPeriodicMonth: null, BilledLeaseResolution.Billed(null), null, 140, Now, SentinelActors.System));
    }
}
