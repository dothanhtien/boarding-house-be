using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.UnitTests.Common;

namespace BoardingHouse.UnitTests.Entities;

public class MeterChainTests
{
    private static readonly DateOnly June1 = new(2026, 6, 1);
    private static readonly DateOnly June10 = new(2026, 6, 10);
    private static readonly DateOnly June15 = new(2026, 6, 15);
    private static readonly DateOnly June20 = new(2026, 6, 20);
    private static readonly DateOnly July1 = new(2026, 7, 1);

    private static Lease ActiveLease(DateOnly? startDate = null) => TestLeases.Active(startDate ?? new DateOnly(2026, 1, 1));

    private static Lease TerminatedOn(DateOnly day, DateOnly? startDate = null)
    {
        var lease = ActiveLease(startDate);
        TestLeases.Terminate(lease, day);
        return lease;
    }

    private static UtilityReading Reading(
        DateOnly readOn, Guid? billedLeaseId, UtilityReadingType type = UtilityReadingType.Periodic) =>
        TestEntities.New<UtilityReading>(new { ReadOn = readOn, BilledLeaseId = billedLeaseId, Type = type });

    private static MeterChain Chain(
        UtilityReading? latest, Lease? active = null, Lease[]? closed = null, Guid[]? movedOut = null) =>
        new(latest, active, closed ?? [], (movedOut ?? []).ToHashSet());

    private static BilledLeaseResolution Periodic(MeterChain chain, DateOnly readOn) =>
        chain.Resolve(UtilityReadingType.Periodic, readOn, moveOutLeaseId: null);

    private static BilledLeaseResolution MoveOut(MeterChain chain, Lease lease, DateOnly readOn) =>
        chain.Resolve(UtilityReadingType.MoveOut, readOn, lease.Id);

    private static BilledLeaseResolution MoveIn(MeterChain chain, DateOnly readOn) =>
        chain.Resolve(UtilityReadingType.MoveIn, readOn, moveOutLeaseId: null);

    [Fact]
    public void Periodic_EmptyRoom_BillsNobody()
    {
        Assert.Equal(BilledLeaseResolution.Billed(null), Periodic(Chain(Reading(June1, null)), July1));
    }

    [Fact]
    public void Periodic_ActiveLease_BillsIt()
    {
        var lease = ActiveLease();

        Assert.Equal(BilledLeaseResolution.Billed(lease.Id), Periodic(Chain(Reading(June1, lease.Id), lease), July1));
    }

    [Fact]
    public void Periodic_LeaseClosedSinceTheLatestReading_TakesItsFinalReading()
    {
        var lease = TerminatedOn(June15);

        Assert.Equal(BilledLeaseResolution.Billed(lease.Id), Periodic(Chain(Reading(June1, lease.Id), closed: [lease]), July1));
    }

    [Fact]
    public void Periodic_LeaseClosedBeforeTheLatestReading_IsSettled()
    {
        var lease = TerminatedOn(June15);

        Assert.Equal(BilledLeaseResolution.Billed(null), Periodic(Chain(Reading(June20, null), closed: [lease]), July1));
    }

    [Fact]
    public void Periodic_LeaseClosedOnTheDayOfItsFinalReading_IsNotBilledAgain()
    {
        var lease = TerminatedOn(June15);

        Assert.Equal(BilledLeaseResolution.Billed(null), Periodic(Chain(Reading(June15, lease.Id), closed: [lease]), July1));
    }

    [Fact]
    public void Periodic_LeaseClosedOnTheDayOfAReadingThatDidNotBillIt_TakesTheNextOne()
    {
        var lease = TerminatedOn(June15);

        Assert.Equal(BilledLeaseResolution.Billed(lease.Id), Periodic(Chain(Reading(June15, null), closed: [lease]), July1));
    }

    [Fact]
    public void Periodic_FirstReading_TakesTheFinalReadingOfALeaseClosedSinceLastMonth()
    {
        var closedLastMonth = TerminatedOn(June15);
        var closedEarlier = TerminatedOn(new DateOnly(2026, 5, 20));

        var resolution = Periodic(Chain(latest: null, closed: [closedEarlier, closedLastMonth]), July1);

        Assert.Equal(BilledLeaseResolution.Billed(closedLastMonth.Id), resolution);
    }

    [Fact]
    public void Periodic_ReadOnBeforeTheClosedLeaseStarted_BillsNobody()
    {
        var lease = TerminatedOn(June20, startDate: June15);

        Assert.Equal(BilledLeaseResolution.Billed(null), Periodic(Chain(Reading(June1, null), closed: [lease]), June10));
    }

    [Fact]
    public void Periodic_ClosedLeaseWithoutMoveOutAndNewActiveLease_AsksForTheMoveOut()
    {
        var closed = TerminatedOn(June15);
        var active = ActiveLease(June15);

        var resolution = Periodic(Chain(Reading(June1, closed.Id), active, [closed]), July1);

        Assert.Equal(BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, closed), resolution);
    }

    [Fact]
    public void Periodic_AfterTheMoveOut_BillsTheActiveLease()
    {
        var closed = TerminatedOn(June15);
        var active = ActiveLease(June15);
        var moveOut = Reading(June15, closed.Id, UtilityReadingType.MoveOut);

        var resolution = Periodic(Chain(moveOut, active, [closed], [closed.Id]), July1);

        Assert.Equal(BilledLeaseResolution.Billed(active.Id), resolution);
    }

    [Fact]
    public void Periodic_AfterMoveOutAndMoveInOnTheSameDay_BillsTheNewLease()
    {
        var closed = TerminatedOn(June15);
        var active = ActiveLease(June15);
        var moveIn = Reading(June15, null, UtilityReadingType.MoveIn);

        var resolution = Periodic(Chain(moveIn, active, [closed], [closed.Id]), July1);

        Assert.Equal(BilledLeaseResolution.Billed(active.Id), resolution);
    }

    [Fact]
    public void MoveOut_ClosedLease_BillsIt()
    {
        var lease = TerminatedOn(June15);

        Assert.Equal(BilledLeaseResolution.Billed(lease.Id), MoveOut(Chain(Reading(June1, lease.Id), closed: [lease]), lease, June15));
    }

    [Fact]
    public void MoveOut_ActiveLease_IsRejected()
    {
        var lease = ActiveLease();

        Assert.Equal(
            BilledLeaseResolution.Fail(UtilityReadingIssue.LeaseNotOpenOnMeter),
            MoveOut(Chain(Reading(June1, lease.Id), lease), lease, June15));
    }

    [Fact]
    public void MoveOut_Twice_IsRejected()
    {
        var lease = TerminatedOn(June15);
        var moveOut = Reading(June15, lease.Id, UtilityReadingType.MoveOut);

        Assert.Equal(
            BilledLeaseResolution.Fail(UtilityReadingIssue.LeaseNotOpenOnMeter),
            MoveOut(Chain(moveOut, closed: [lease], movedOut: [lease.Id]), lease, June20));
    }

    [Fact]
    public void MoveOut_LaterOfTwoClosedLeases_AsksForTheEarlierOneFirst()
    {
        var earlier = TerminatedOn(June10);
        var later = TerminatedOn(June15, startDate: June10);

        var resolution = MoveOut(Chain(Reading(June1, earlier.Id), closed: [later, earlier]), later, June15);

        Assert.Equal(BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, earlier), resolution);
    }

    [Fact]
    public void MoveIn_AfterTheMoveOut_BillsNobody()
    {
        var closed = TerminatedOn(June15);
        var active = ActiveLease(June15);
        var moveOut = Reading(June15, closed.Id, UtilityReadingType.MoveOut);

        Assert.Equal(BilledLeaseResolution.Billed(null), MoveIn(Chain(moveOut, active, [closed], [closed.Id]), June20));
    }

    [Fact]
    public void MoveIn_WithoutTheMoveOut_AsksForIt()
    {
        var closed = TerminatedOn(June15);
        var active = ActiveLease(June15);

        var resolution = MoveIn(Chain(Reading(June1, closed.Id), active, [closed]), June20);

        Assert.Equal(BilledLeaseResolution.Fail(UtilityReadingIssue.MoveOutMissing, closed), resolution);
    }

    [Fact]
    public void MoveIn_ActiveLeaseAlreadyBilled_IsRejected()
    {
        var active = ActiveLease();

        Assert.Equal(
            BilledLeaseResolution.Fail(UtilityReadingIssue.AlreadyMovedIn),
            MoveIn(Chain(Reading(June1, active.Id), active), June20));
    }

    [Fact]
    public void ClosedLeasesSince_IsTheEarliestLatestReadingOrTheFirstDayOfTheMonthBefore()
    {
        Assert.Equal(June1, MeterChain.ClosedLeasesSince([Reading(June15, null)], July1));
        Assert.Equal(new DateOnly(2026, 5, 20), MeterChain.ClosedLeasesSince([Reading(new DateOnly(2026, 5, 20), null)], July1));
        Assert.Equal(June1, MeterChain.ClosedLeasesSince([], July1));
    }
}
