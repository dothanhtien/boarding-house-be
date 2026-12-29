using BoardingHouse.UnitTests.Fixtures;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.UnitTests.Entities;

public class LeaseTests
{
    private static readonly DateOnly StartDate = new(2026, 1, 1);
    private static readonly DateOnly EndDate = new(2026, 12, 31);
    private static readonly DateTimeOffset Now = new(2026, 10, 15, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);
    private static readonly Guid ActorId = Guid.NewGuid();
    private static readonly Guid PropertyId = Guid.NewGuid();

    private sealed record TenantSpec(User User, bool IsRepresentative, DateOnly? JoinedDate, DateOnly? LeftDate);

    private static Lease NewLease(LeaseStatus status, params TenantSpec[] tenants)
    {
        if (status == LeaseStatus.Draft && tenants.Any(t => t.LeftDate is not null))
        {
            throw new ArgumentException("Only an active lease can have tenants who moved out", nameof(tenants));
        }

        if (status != LeaseStatus.Draft && !tenants.Any(t => t.IsRepresentative))
        {
            tenants = [.. tenants, NewTenant(isRepresentative: true)];
        }

        var lease = NewDraft(tenants);

        if (status == LeaseStatus.Draft)
        {
            return lease;
        }

        TestLeases.Activate(lease, Now, StartDate, SentinelActors.System);

        var moveOuts = tenants
            .Where(t => t.LeftDate is not null)
            .Select(t => new TenantChange { TenantId = Of(lease, t).Id, LeftDate = t.LeftDate })
            .ToList();
        if (moveOuts.Count > 0)
        {
            UpdateTenants(lease, moveOuts);
        }

        switch (status)
        {
            case LeaseStatus.Terminated:
                lease.Terminate(Now, Today, SentinelActors.System, leftDate: null, "reason");
                break;
            case LeaseStatus.Expired:
                lease.Expire(Now, EndDate.AddDays(1));
                break;
        }

        return lease;
    }

    private static Lease NewDraft(TenantSpec[] tenants, params LeaseUtilityServiceSelection[] utilityServices)
    {
        var room = TestRooms.New(propertyId: PropertyId);
        var users = tenants.Select(t => t.User).ToArray();
        var lease = Lease.CreateDraft(
            Guid.NewGuid(), room, previousLeaseId: null, "HD-TEST", StartDate, EndDate,
            monthlyRent: 3_000_000, depositAmount: 3_000_000,
            tenants.Select(t => NewTenantChange(t.User, t.IsRepresentative, t.JoinedDate)).ToList(),
            UsersOf(users),
            utilityServices, Now, SentinelActors.System);
        TestLeases.Track(lease, room, users);
        return lease;
    }

    private static User NewUser(bool isActive = true) => TestEntities.New<User>(new
    {
        FullName = "Tenant",
        Phone = "0900000000",
        PasswordHash = "hash",
        IsActive = isActive,
        CreatedBy = SentinelActors.System
    });

    private static TenantSpec NewTenant(
        DateOnly? joinedDate = null, DateOnly? leftDate = null, bool isRepresentative = false, User? user = null) =>
        new(user ?? NewUser(), isRepresentative, joinedDate, leftDate);

    private static LeaseTenant Of(Lease lease, TenantSpec tenant) => lease.Tenants.Single(t => t.UserId == tenant.User.Id);

    private static UtilityService NewService(
        decimal defaultUnitPrice,
        bool isActive = true,
        UtilityBillingMethod billingMethod = UtilityBillingMethod.Fixed,
        Guid? propertyId = null) => TestEntities.New<UtilityService>(new
        {
            PropertyId = propertyId ?? PropertyId,
            Name = "Service",
            Type = UtilityType.Other,
            BillingMethod = billingMethod,
            Unit = "month",
            DefaultUnitPrice = defaultUnitPrice,
            IsActive = isActive,
            CreatedBy = SentinelActors.System
        });

    private static readonly IReadOnlyDictionary<Guid, User> NoUsers = new Dictionary<Guid, User>();

    private static TenantChange NewTenantChange(User user, bool isRepresentative = false, DateOnly? joinedDate = null) =>
        new() { UserId = user.Id, IsRepresentative = isRepresentative, JoinedDate = joinedDate };

    private static IReadOnlyDictionary<Guid, User> UsersOf(params User[] users) => users.ToDictionary(u => u.Id);

    // Both steps of a tenant update, as LeaseService runs them (minus the save in between).
    private static void UpdateTenants(Lease lease, IReadOnlyList<TenantChange> changes, params User[] newUsers) =>
        UpdateTenants(lease, lease.CurrentTerms, changes, newUsers);

    private static void UpdateTenants(
        Lease lease, LeaseTerms terms, IReadOnlyList<TenantChange> changes, params User[] newUsers)
    {
        var users = newUsers.ToDictionary(u => u.Id);
        lease.Update(terms, changes, users, TestLeases.RoomOf(lease), Today, ActorId);
        if (lease.HasPendingTenantChanges)
        {
            lease.ApplyPendingTenantChanges();
        }

        TestLeases.TrackUsers(lease, newUsers);
    }

    public static TheoryData<LeaseStatus, LeaseStatus, bool> AllTransitions()
    {
        var allowed = new HashSet<(LeaseStatus, LeaseStatus)>
        {
            (LeaseStatus.Draft, LeaseStatus.Active),
            (LeaseStatus.Active, LeaseStatus.Expired),
            (LeaseStatus.Active, LeaseStatus.Terminated)
        };

        var data = new TheoryData<LeaseStatus, LeaseStatus, bool>();
        foreach (var from in Enum.GetValues<LeaseStatus>())
        {
            foreach (var to in Enum.GetValues<LeaseStatus>())
            {
                data.Add(from, to, allowed.Contains((from, to)));
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllTransitions))]
    public void CanTransitionTo_OnlyAllowsDeclaredEdges(LeaseStatus from, LeaseStatus to, bool expected)
    {
        Assert.Equal(expected, NewLease(from).CanTransitionTo(to));
    }

    [Fact]
    public void CanTransitionTo_OpenEndedActiveLease_CannotExpire()
    {
        var lease = NewLease(LeaseStatus.Draft, NewTenant(isRepresentative: true));
        lease.Update(lease.CurrentTerms with { EndDate = null }, tenantChanges: null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId);
        TestLeases.Activate(lease, Now, Today, ActorId);

        Assert.False(lease.CanTransitionTo(LeaseStatus.Expired));
    }

    [Fact]
    public void CreateDraft_FallsBackToRoomPricesAndRecordsHistory()
    {
        var room = TestRooms.New(monthlyRent: 2_500_000, depositAmount: 5_000_000);
        var user = NewUser();

        var lease = Lease.CreateDraft(
            Guid.NewGuid(), room, previousLeaseId: null, "HD-1", StartDate, EndDate,
            monthlyRent: null, depositAmount: null, [NewTenantChange(user, isRepresentative: true)], UsersOf(user),
            utilityServices: [], Now, ActorId);
        var history = Assert.Single(lease.StatusHistories);

        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.Equal((2_500_000m, 5_000_000m), (lease.MonthlyRent, lease.DepositAmount));
        var tenant = Assert.Single(lease.Tenants);
        Assert.Equal((user.Id, true, ActorId), (tenant.UserId, tenant.IsRepresentative, tenant.CreatedBy));
        Assert.Equal((lease.Id, (LeaseStatus?)null, LeaseStatus.Draft, (Guid?)ActorId, Now),
            (history.LeaseId, history.OldStatus, history.NewStatus, history.ChangedBy, history.ChangedAt));
    }

    [Fact]
    public void CreateDraft_NoRentAnywhere_Throws()
    {
        var room = TestRooms.New();

        var ex = Assert.Throws<DomainException>(() => Lease.CreateDraft(
            Guid.NewGuid(), room, null, "HD-1", StartDate, EndDate, monthlyRent: null, depositAmount: 1, [], NoUsers, [], Now, ActorId));

        Assert.Equal("MonthlyRent is required because the room has no listed rent", ex.Message);
    }

    [Fact]
    public void CreateDraft_MoreTenantsThanCapacity_Throws()
    {
        var room = TestRooms.New(capacity: 1);
        var (first, second) = (NewUser(), NewUser());

        Assert.Throws<DomainException>(() => Lease.CreateDraft(
            Guid.NewGuid(), room, null, "HD-1", StartDate, EndDate, 1, 1,
            [NewTenantChange(first, isRepresentative: true), NewTenantChange(second)], UsersOf(first, second), [], Now, ActorId));
    }

    [Fact]
    public void CreateDraft_InactiveUser_Throws()
    {
        var room = TestRooms.New();

        var inactive = NewUser(isActive: false);

        Assert.Throws<DomainException>(() => Lease.CreateDraft(
            Guid.NewGuid(), room, null, "HD-1", StartDate, EndDate, 1, 1,
            [NewTenantChange(inactive, isRepresentative: true)], UsersOf(inactive), [], Now, ActorId));
    }

    [Fact]
    public void CreateDraft_JoinedDateOutsideTerm_Throws()
    {
        var room = TestRooms.New();

        var user = NewUser();

        Assert.Throws<DomainException>(() => Lease.CreateDraft(
            Guid.NewGuid(), room, null, "HD-1", StartDate, EndDate, 1, 1,
            [NewTenantChange(user, isRepresentative: true, joinedDate: EndDate)], UsersOf(user), [], Now, ActorId));
    }

    [Theory]
    [InlineData("2026-06-16", "2027-06-16", false)]
    [InlineData("2026-06-16", "2027-06-15", true)]
    [InlineData("2026-06-16", "2027-06-17", true)]
    [InlineData("2026-01-31", "2026-02-28", false)]
    [InlineData("2026-01-31", "2026-02-27", true)]
    public void CreateDraft_EndDateOnTheFirstDayOfAPeriod_Throws(string startDate, string endDate, bool allowed)
    {
        var ex = Record.Exception(() => TestLeases.Draft(DateOnly.Parse(startDate), DateOnly.Parse(endDate)));

        if (allowed)
        {
            Assert.Null(ex);
            return;
        }

        Assert.Equal(DomainErrorKind.Validation, Assert.IsType<DomainException>(ex).Kind);
        Assert.Contains($"use {DateOnly.Parse(endDate).AddDays(-1):yyyy-MM-dd}", ex.Message);
    }

    [Fact]
    public void Update_DraftLeaseWithEndDateOnTheFirstDayOfAPeriod_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft);
        var terms = lease.CurrentTerms with { EndDate = StartDate.AddYears(1) };

        Assert.Throws<DomainException>(
            () => lease.Update(terms, tenantChanges: null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId));
    }

    [Fact]
    public void Update_DraftSavedBeforeTheEndDateRule_IsAllowedUntilItsTermsChange()
    {
        var lease = NewLease(LeaseStatus.Draft);
        TestEntities.Set(lease, new { EndDate = (DateOnly?)StartDate.AddYears(1) });

        lease.Update(lease.CurrentTerms, tenantChanges: null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId);

        Assert.Throws<DomainException>(() => lease.Update(
            lease.CurrentTerms with { MonthlyRent = 4_000_000 }, null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId));
    }

    // Leases signed before this rule keep their end date, and their tenants can still be edited
    [Fact]
    public void Update_ActiveLeaseWithEndDateOnTheFirstDayOfAPeriod_IsAllowed()
    {
        var lease = NewLease(LeaseStatus.Active);
        TestEntities.Set(lease, new { EndDate = (DateOnly?)StartDate.AddYears(1) });

        lease.Update(lease.CurrentTerms, tenantChanges: null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId);
    }

    [Fact]
    public void Update_DraftLease_ChangesTerms()
    {
        var lease = NewLease(LeaseStatus.Draft);
        var terms = lease.CurrentTerms with { MonthlyRent = 4_000_000, EndDate = new DateOnly(2027, 5, 31) };

        lease.Update(terms, tenantChanges: null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId);

        Assert.Equal(terms, lease.CurrentTerms);
    }

    [Fact]
    public void Update_ActiveLeaseWithChangedTerms_ThrowsConflict()
    {
        var lease = NewLease(LeaseStatus.Active);

        var ex = Assert.Throws<DomainException>(() =>
            lease.Update(lease.CurrentTerms with { MonthlyRent = 1 }, null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void Update_ActiveLeaseWithSameTerms_IsAllowed()
    {
        var lease = NewLease(LeaseStatus.Active);

        lease.Update(lease.CurrentTerms, null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId);
    }

    [Theory]
    [InlineData(LeaseStatus.Expired)]
    [InlineData(LeaseStatus.Terminated)]
    public void Update_ClosedLease_ThrowsConflict(LeaseStatus status)
    {
        var lease = NewLease(status);

        var ex = Assert.Throws<DomainException>(() => lease.Update(lease.CurrentTerms, null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void Update_EndDateNotAfterStartDate_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft);

        Assert.Throws<DomainException>(() =>
            lease.Update(lease.CurrentTerms with { EndDate = StartDate }, null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId));
    }

    [Fact]
    public void Update_SelfAsPreviousLease_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft);

        Assert.Throws<DomainException>(() =>
            lease.Update(lease.CurrentTerms with { PreviousLeaseId = lease.Id }, null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId));
    }

    [Fact]
    public void Update_NewStartDateAndTenantJoinedDateTogether_ChecksTheFinalState()
    {
        var tenant = NewTenant(joinedDate: new DateOnly(2026, 1, 5));
        var lease = NewLease(LeaseStatus.Draft, tenant);
        var newStart = new DateOnly(2026, 2, 1);

        UpdateTenants(
            lease,
            lease.CurrentTerms with { StartDate = newStart },
            [new TenantChange { TenantId = Of(lease, tenant).Id, JoinedDate = newStart }]);

        Assert.Equal(newStart, Of(lease, tenant).JoinedDate);
    }

    [Fact]
    public void Update_NewStartDateLeavesTenantJoinedBefore_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft, NewTenant(joinedDate: new DateOnly(2026, 1, 5)));

        Assert.Throws<DomainException>(() =>
            lease.Update(lease.CurrentTerms with { StartDate = new DateOnly(2026, 2, 1) }, null, NoUsers, TestLeases.RoomOf(lease), Today, ActorId));
    }

    [Fact]
    public void UpdateTenants_SwapRepresentativeInOneBatch_IsAllowed()
    {
        var oldRepresentative = NewTenant(joinedDate: StartDate, isRepresentative: true);
        var newRepresentative = NewTenant(joinedDate: StartDate);
        var lease = NewLease(LeaseStatus.Active, oldRepresentative, newRepresentative);

        UpdateTenants(lease,
        [
            new TenantChange { TenantId = Of(lease, oldRepresentative).Id, IsRepresentative = false },
            new TenantChange { TenantId = Of(lease, newRepresentative).Id, IsRepresentative = true }
        ]);

        Assert.False(Of(lease, oldRepresentative).IsRepresentative);
        Assert.True(Of(lease, newRepresentative).IsRepresentative);
    }

    [Fact]
    public void UpdateTenants_MoveOutAndAddReplacement_AddsNewTenantJoiningToday()
    {
        var room = TestRooms.New(capacity: 1);
        var leaving = NewTenant(joinedDate: StartDate, isRepresentative: true);
        var lease = TestEntities.Set(NewLease(LeaseStatus.Active, leaving), new { Room = room });
        var newcomer = NewUser();

        UpdateTenants(lease,
        [
            new TenantChange { TenantId = Of(lease, leaving).Id, IsRepresentative = false, LeftDate = Today },
            new TenantChange { UserId = newcomer.Id, IsRepresentative = true }
        ], newcomer);

        var tenant = Assert.Single(lease.Tenants, t => t.UserId == newcomer.Id);
        Assert.Equal((newcomer.Id, Today, true, ActorId), (tenant.UserId, tenant.JoinedDate, tenant.IsRepresentative, tenant.CreatedBy));
        Assert.Equal(Today, Of(lease, leaving).LeftDate);
    }

    [Fact]
    public void UpdateTenants_TwoRepresentatives_Throws()
    {
        var representative = NewTenant(isRepresentative: true);
        var other = NewTenant();
        var lease = NewLease(LeaseStatus.Draft, representative, other);

        Assert.Throws<DomainException>(() =>
            UpdateTenants(lease, [new TenantChange { TenantId = Of(lease, other).Id, IsRepresentative = true }]));
    }

    [Fact]
    public void UpdateTenants_MoreThanCapacity_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft, NewTenant());
        TestLeases.RoomOf(lease).Update(TestLeases.RoomOf(lease).Details with { Capacity = 1 });
        var user = NewUser();

        Assert.Throws<DomainException>(() => UpdateTenants(lease, [new TenantChange { UserId = user.Id }], user));
    }

    [Fact]
    public void UpdateTenants_RemoveFromActiveLease_ThrowsConflict()
    {
        var tenant = NewTenant(joinedDate: StartDate, isRepresentative: true);
        var lease = NewLease(LeaseStatus.Active, tenant);

        var ex = Assert.Throws<DomainException>(() =>
            UpdateTenants(lease, [new TenantChange { TenantId = Of(lease, tenant).Id, IsDeleted = true }]));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void UpdateTenants_LeftDateInTheFuture_Throws()
    {
        var tenant = NewTenant(joinedDate: StartDate);
        var representative = NewTenant(joinedDate: StartDate, isRepresentative: true);
        var lease = NewLease(LeaseStatus.Active, tenant, representative);

        Assert.Throws<DomainException>(() => UpdateTenants(lease,
            [new TenantChange { TenantId = Of(lease, tenant).Id, LeftDate = Today.AddDays(1) }]));
    }

    [Theory]
    [InlineData(-3, null, true)]
    [InlineData(-3, 0, true)]
    [InlineData(-3, -1, false)]
    [InlineData(0, null, false)]
    [InlineData(null, null, false)]
    public void GetUserIdsOfReopenedStays_ReturnsOnlyPastStaysMadeCurrentAgain(int? leftBefore, int? leftAfter, bool reopened)
    {
        DateOnly? FromToday(int? days) => days is { } value ? Today.AddDays(value) : null;
        var tenant = NewTenant(joinedDate: StartDate);
        var lease = NewLease(LeaseStatus.Active, tenant);
        var leaseTenant = Of(lease, tenant);
        TestEntities.Set(leaseTenant, new { LeftDate = FromToday(leftBefore) });

        var userIds = lease.GetUserIdsOfReopenedStays(
            [new TenantChange { TenantId = leaseTenant.Id, LeftDate = FromToday(leftAfter) }], Today);

        Assert.Equal(reopened ? [leaseTenant.UserId] : [], userIds);
        Assert.Empty(lease.GetUserIdsOfReopenedStays([new TenantChange { TenantId = leaseTenant.Id }], Today));
    }

    [Fact]
    public void UpdateTenants_UnknownTenant_ThrowsNotFound()
    {
        var lease = NewLease(LeaseStatus.Draft);

        var ex = Assert.Throws<DomainException>(() =>
            UpdateTenants(lease, [new TenantChange { TenantId = Guid.NewGuid(), IsRepresentative = true }]));

        Assert.Equal(DomainErrorKind.NotFound, ex.Kind);
    }

    [Fact]
    public void UpdateTenants_InactiveNewUser_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft);
        var inactive = NewUser(isActive: false);

        Assert.Throws<DomainException>(() => UpdateTenants(lease, [new TenantChange { UserId = inactive.Id }], inactive));
    }

    [Fact]
    public void UpdateTenants_AddWithoutUser_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft);

        var ex = Assert.Throws<DomainException>(() => UpdateTenants(lease, [new TenantChange()]));

        Assert.Equal("UserId is required to add a tenant", ex.Message);
    }

    [Fact]
    public void UpdateTenants_RemoveATenantNotYetAdded_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft);
        var user = NewUser();

        var ex = Assert.Throws<DomainException>(() =>
            UpdateTenants(lease, [NewTenantChange(user) with { IsDeleted = true }], user));

        Assert.Equal("Only existing tenants can be removed", ex.Message);
    }

    [Fact]
    public void UpdateTenants_ClearJoinedDateOnActiveLease_Throws()
    {
        var tenant = NewTenant(isRepresentative: true);
        var lease = NewLease(LeaseStatus.Active, tenant);

        var ex = Assert.Throws<DomainException>(() =>
            UpdateTenants(lease, [new TenantChange { TenantId = Of(lease, tenant).Id, JoinedDate = (DateOnly?)null }]));

        Assert.Equal("JoinedDate cannot be cleared on an active lease", ex.Message);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    public void UpdateTenants_Rejoin_OnlyFromTheDayTheyLeft(int daysAfterLeaving, bool allowed)
    {
        var leftDate = Today.AddDays(-30);
        var tenant = NewTenant(leftDate: leftDate);
        var lease = NewLease(LeaseStatus.Active, tenant);

        var ex = Record.Exception(() => UpdateTenants(
            lease, [NewTenantChange(tenant.User, joinedDate: leftDate.AddDays(daysAfterLeaving))], tenant.User));

        if (allowed)
        {
            Assert.Null(ex);
            Assert.Equal(2, lease.Tenants.Count(t => t.UserId == tenant.User.Id));
        }
        else
        {
            Assert.Contains("cannot rejoin before the LeftDate", Assert.IsType<DomainException>(ex).Message);
        }
    }

    [Fact]
    public void UpdateTenants_MoreThanTheLeaseMaximum_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft);
        var users = Enumerable.Range(0, Lease.MaxTenants + 1).Select(_ => NewUser()).ToArray();

        var ex = Assert.Throws<DomainException>(() =>
            UpdateTenants(lease, users.Select(u => NewTenantChange(u)).ToList(), users));

        Assert.Equal($"A lease must not have more than {Lease.MaxTenants} current tenants", ex.Message);
    }

    [Theory]
    [InlineData(null, "A tenant who has moved out cannot be the representative")]
    [InlineData(false, "An active lease must keep at least one tenant who has not moved out")]
    public void UpdateTenants_LastTenantMovesOut_Throws(bool? isRepresentative, string message)
    {
        var tenant = NewTenant(isRepresentative: true);
        var lease = NewLease(LeaseStatus.Active, tenant);

        var ex = Assert.Throws<DomainException>(() => UpdateTenants(
            lease, [new TenantChange { TenantId = Of(lease, tenant).Id, LeftDate = Today, IsRepresentative = isRepresentative }]));

        Assert.Equal(message, ex.Message);
    }

    [Fact]
    public void UpdateTenants_RemoveFromDraft_RemovesFromCollection()
    {
        var tenant = NewTenant();
        var lease = NewLease(LeaseStatus.Draft, tenant);

        UpdateTenants(lease, [new TenantChange { TenantId = Of(lease, tenant).Id, IsDeleted = true }]);

        Assert.Empty(lease.Tenants);
    }

    [Fact]
    public void Activate_FromDraft_SetsStatusJoinedDatesAndRaisesLeaseActivated()
    {
        var joinedLater = new DateOnly(2026, 2, 1);
        var defaulted = NewTenant(isRepresentative: true);
        var explicitJoin = NewTenant(joinedDate: joinedLater);
        var lease = NewLease(LeaseStatus.Draft, defaulted, explicitJoin);

        TestLeases.Activate(lease, Now, Today, ActorId);
        var history = lease.StatusHistories.Last();

        Assert.Equal(LeaseStatus.Active, lease.Status);
        Assert.Equal(Now, lease.SignedAt);
        Assert.Equal(StartDate, Of(lease, defaulted).JoinedDate);
        Assert.Equal(joinedLater, Of(lease, explicitJoin).JoinedDate);
        Assert.Equal(new LeaseActivated(lease.Id, lease.RoomId), Assert.Single(lease.PullDomainEvents()));
        Assert.Equal(((LeaseStatus?)LeaseStatus.Draft, LeaseStatus.Active, (Guid?)ActorId, Now),
            (history.OldStatus, history.NewStatus, history.ChangedBy, history.ChangedAt));
    }

    [Theory]
    [InlineData(LeaseStatus.Active)]
    [InlineData(LeaseStatus.Expired)]
    [InlineData(LeaseStatus.Terminated)]
    public void Activate_FromNonDraft_ThrowsConflict(LeaseStatus status)
    {
        var ex = Assert.Throws<DomainException>(() => TestLeases.Activate(NewLease(status), Now, Today, ActorId));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void Activate_WithoutTenants_Throws()
    {
        var ex = Assert.Throws<DomainException>(() => TestLeases.Activate(NewLease(LeaseStatus.Draft), Now, Today, ActorId));

        Assert.Equal("A lease must have at least one tenant to be activated", ex.Message);
    }

    [Fact]
    public void Activate_WithoutRepresentative_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft, NewTenant());

        Assert.Throws<DomainException>(() => TestLeases.Activate(lease, Now, Today, ActorId));
    }

    [Fact]
    public void Activate_WithInactiveTenant_Throws()
    {
        var user = NewUser();
        var lease = NewLease(LeaseStatus.Draft, NewTenant(isRepresentative: true, user: user));
        user.SetActive(false, DateTimeOffset.UtcNow);

        Assert.Throws<DomainException>(() => TestLeases.Activate(lease, Now, Today, ActorId));
    }

    [Fact]
    public void Activate_EndDatePassed_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft, NewTenant(isRepresentative: true));

        Assert.Throws<DomainException>(() => TestLeases.Activate(lease, Now, EndDate, ActorId));
    }

    [Fact]
    public void Activate_DeletedTenantUser_Throws()
    {
        var user = NewUser();
        var lease = NewLease(LeaseStatus.Draft, NewTenant(isRepresentative: true, user: user));

        var ex = Assert.Throws<DomainException>(
            () => lease.Activate(TestLeases.RoomOf(lease), new Dictionary<Guid, User>(), Now, Today, ActorId));

        Assert.Equal($"User '{user.Id}' is inactive and cannot be a tenant of an active lease", ex.Message);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Theory]
    [InlineData("2026-06-19", false, true)]
    [InlineData("2026-06-20", false, false)]
    [InlineData("2026-06-21", true, true)]
    [InlineData("2026-06-30", true, true)]
    [InlineData("2026-07-01", true, false)]
    public void EnsureStartsAfterStaysOf_ComparesWithTheStayOrForARenewalWithThePaidPeriod(string startDate, bool isRenewal, bool overlaps)
    {
        var closed = TestLeases.Active(new DateOnly(2026, 1, 1), endDate: new DateOnly(2026, 12, 31));
        TestLeases.Terminate(closed, new DateOnly(2026, 6, 20));
        var lease = TestLeases.Draft(DateOnly.Parse(startDate), previousLeaseId: isRenewal ? closed.Id : null);

        var ex = Record.Exception(() => lease.EnsureStartsAfterStaysOf([closed], isRenewal ? [closed.Id] : []));

        if (!overlaps)
        {
            Assert.Null(ex);
            return;
        }

        Assert.Equal(DomainErrorKind.Conflict, Assert.IsType<DomainException>(ex).Kind);
        Assert.Contains(isRenewal ? "must start on 2026-07-01" : "2026-06-20", ex.Message);
    }

    [Fact]
    public void EnsureStartsAfterStaysOf_LeaseTerminatedBeforeItsStartDate_IsIgnored()
    {
        var backedOut = TestLeases.Active(new DateOnly(2026, 6, 10));
        TestLeases.TerminateBeforeStart(backedOut, new DateOnly(2026, 6, 5));
        var lease = TestLeases.Draft(new DateOnly(2026, 6, 6));

        lease.EnsureStartsAfterStaysOf([backedOut], [backedOut.Id]);

        Assert.True(backedOut.EndedBeforeStart);
    }

    [Theory]
    [InlineData("2026-08-15", true)]
    [InlineData("2026-08-16", false)]
    public void EnsureStartsAfterBilledRent_WaitsForTheEndOfTheLatestInvoicedPeriod(string startDate, bool refused)
    {
        var leaseStart = new DateOnly(2026, 6, 16);
        var renewal = TestLeases.Draft(DateOnly.Parse(startDate));

        var ex = Record.Exception(() => renewal.EnsureStartsAfterBilledRent(
        [
            new BilledRent("INV-JULY", BillingPeriod.Of(BillingMonth.Of(new DateOnly(2026, 7, 1)), leaseStart)),
            new BilledRent("INV-JUNE", BillingPeriod.Of(BillingMonth.Of(leaseStart), leaseStart))
        ]));

        if (!refused)
        {
            Assert.Null(ex);
            return;
        }

        Assert.Equal(DomainErrorKind.Conflict, Assert.IsType<DomainException>(ex).Kind);
        Assert.Contains("INV-JULY", ex.Message);
        Assert.Contains("2026-08-16", ex.Message);
    }

    [Fact]
    public void EnsureStartsAfterBilledRent_NothingInvoiced_Passes() =>
        TestLeases.Draft(new DateOnly(2026, 7, 16)).EnsureStartsAfterBilledRent([]);

    [Fact]
    public void Activate_DraftSavedBeforeTheEndDateRule_ThrowsAndStaysDraft()
    {
        var lease = TestLeases.Draft(new DateOnly(2026, 6, 16));
        TestEntities.Set(lease, new { EndDate = (DateOnly?)new DateOnly(2027, 6, 16) });

        var ex = Assert.Throws<DomainException>(() => TestLeases.Activate(lease, Now, Today, ActorId));

        Assert.Contains("use 2027-06-15", ex.Message);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public void Activate_AnotherRoom_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft, NewTenant(isRepresentative: true));

        Assert.Throws<InvalidOperationException>(
            () => lease.Activate(TestRooms.New(), TestLeases.TenantUsersOf(lease), Now, Today, ActorId));
        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.Empty(lease.PullDomainEvents());
    }

    [Fact]
    public void Terminate_SetsFieldsMovesOutCurrentTenantsAndRaisesLeaseEnded()
    {
        var movedOutEarlier = new DateOnly(2026, 5, 1);
        var current = NewTenant();
        var alreadyLeft = NewTenant(leftDate: movedOutEarlier);
        var lease = NewLease(LeaseStatus.Active, current, alreadyLeft);
        var leftDate = new DateOnly(2026, 10, 15);

        lease.Terminate(Now, Today, ActorId, leftDate, "Moved to another city");
        var history = lease.StatusHistories.Last();

        Assert.Equal(LeaseStatus.Terminated, lease.Status);
        Assert.Equal(Now, lease.TerminatedAt);
        Assert.Equal("Moved to another city", lease.TerminationReason);
        Assert.Equal(leftDate, Of(lease, current).LeftDate);
        Assert.Equal(movedOutEarlier, Of(lease, alreadyLeft).LeftDate);
        Assert.Contains(new LeaseEnded(lease.Id, lease.RoomId), lease.PullDomainEvents());
        Assert.Equal(((LeaseStatus?)LeaseStatus.Active, LeaseStatus.Terminated, (string?)"Moved to another city"),
            (history.OldStatus, history.NewStatus, history.Reason));
    }

    [Fact]
    public void Terminate_WithoutLeftDate_UsesToday()
    {
        var tenant = NewTenant();
        var lease = NewLease(LeaseStatus.Active, tenant);

        lease.Terminate(Now, Today, ActorId, leftDate: null, "reason");

        Assert.Equal(Today, Of(lease, tenant).LeftDate);
    }

    [Fact]
    public void Terminate_ClampsMoveOutRecordedAfterLeftDate()
    {
        var leftAfter = NewTenant(leftDate: new DateOnly(2026, 10, 15));
        var lease = NewLease(LeaseStatus.Active, leftAfter);
        var leftDate = new DateOnly(2026, 10, 10);

        lease.Terminate(Now, Today, ActorId, leftDate, "reason");

        Assert.Equal(leftDate, Of(lease, leftAfter).LeftDate);
    }

    [Fact]
    public void Terminate_LeftDateInTheFuture_Throws()
    {
        var lease = NewLease(LeaseStatus.Active, NewTenant());

        Assert.Throws<DomainException>(() => lease.Terminate(Now, Today, ActorId, Today.AddDays(1), "reason"));
    }

    [Fact]
    public void Terminate_LeftDateBeforeATenantJoined_Throws()
    {
        var lease = NewLease(LeaseStatus.Active, NewTenant(joinedDate: new DateOnly(2026, 6, 1)));

        Assert.Throws<DomainException>(() => lease.Terminate(Now, Today, ActorId, new DateOnly(2026, 5, 1), "reason"));
    }

    [Fact]
    public void Terminate_FromDraft_ThrowsConflict()
    {
        var ex = Assert.Throws<DomainException>(
            () => NewLease(LeaseStatus.Draft).Terminate(Now, Today, ActorId, StartDate, "reason"));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void Expire_MovesOutCurrentTenantsOnEndDateRaisesLeaseEndedAndRecordsHistory()
    {
        var tenant = NewTenant();
        var lease = NewLease(LeaseStatus.Active, tenant);

        lease.Expire(Now, EndDate.AddDays(1));
        var history = lease.StatusHistories.Last();

        Assert.Equal(LeaseStatus.Expired, lease.Status);
        Assert.Equal(EndDate, Of(lease, tenant).LeftDate);
        Assert.Contains(new LeaseEnded(lease.Id, lease.RoomId), lease.PullDomainEvents());
        Assert.Equal(((LeaseStatus?)LeaseStatus.Active, LeaseStatus.Expired), (history.OldStatus, history.NewStatus));
        Assert.Null(history.ChangedBy);
        Assert.Equal(Lease.ExpiredReason, history.Reason);
    }

    [Fact]
    public void EnsureCanBeRenewedFor_OtherRoom_Throws()
    {
        var previous = NewLease(LeaseStatus.Expired);

        Assert.Throws<DomainException>(() => previous.EnsureCanBeRenewedFor(Guid.NewGuid(), renewedByAnotherLease: false));
    }

    [Fact]
    public void EnsureCanBeRenewedFor_Draft_Throws()
    {
        var previous = NewLease(LeaseStatus.Draft);

        Assert.Throws<DomainException>(() => previous.EnsureCanBeRenewedFor(previous.RoomId, renewedByAnotherLease: false));
    }

    [Fact]
    public void EnsureCanBeRenewedFor_AlreadyRenewed_ThrowsConflict()
    {
        var previous = NewLease(LeaseStatus.Expired);

        var ex = Assert.Throws<DomainException>(
            () => previous.EnsureCanBeRenewedFor(previous.RoomId, renewedByAnotherLease: true));

        Assert.Equal((DomainErrorKind.Conflict, Lease.AlreadyRenewedMessage), (ex.Kind, ex.Message));
    }

    [Fact]
    public void EnsureCanBeRenewedFor_SameRoomNotRenewed_DoesNotThrow()
    {
        var previous = NewLease(LeaseStatus.Expired);

        Assert.Null(Record.Exception(() => previous.EnsureCanBeRenewedFor(previous.RoomId, renewedByAnotherLease: false)));
    }

    [Fact]
    public void EnsureCanBeDeleted_NonDraft_ThrowsConflict()
    {
        var ex = Assert.Throws<DomainException>(
            () => NewLease(LeaseStatus.Active).EnsureCanBeDeleted(renewedByAnotherLease: false));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void EnsureCanBeDeleted_RenewedDraft_ThrowsConflict()
    {
        var ex = Assert.Throws<DomainException>(
            () => NewLease(LeaseStatus.Draft).EnsureCanBeDeleted(renewedByAnotherLease: true));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void EnsureCanBeDeleted_DraftNotRenewed_DoesNotThrow()
    {
        Assert.Null(Record.Exception(() => NewLease(LeaseStatus.Draft).EnsureCanBeDeleted(renewedByAnotherLease: false)));
    }

    [Fact]
    public void CreateDraft_WithUtilityServices_AttachesWithOverrideAndQuantity()
    {
        var airConditioner = NewService(defaultUnitPrice: 150_000);

        var lease = NewDraft([], new LeaseUtilityServiceSelection(airConditioner, UnitPriceOverride: 120_000, Quantity: 2));

        var attached = Assert.Single(lease.UtilityServices);
        Assert.Equal(lease.Id, attached.LeaseId);
        Assert.Equal(airConditioner.Id, attached.ServiceId);
        Assert.Equal(120_000, attached.UnitPriceOverride);
        Assert.Equal(120_000, attached.EffectiveUnitPrice(airConditioner));
        Assert.Equal(2, attached.Quantity);
        Assert.True(attached.IsActive);
        Assert.Equal(SentinelActors.System, attached.CreatedBy);
    }

    [Fact]
    public void CreateDraft_InactiveService_Throws()
    {
        var inactive = NewService(defaultUnitPrice: 50_000, isActive: false);

        Assert.Throws<DomainException>(() => NewDraft([], new LeaseUtilityServiceSelection(inactive, null, 1)));
    }

    [Fact]
    public void CreateDraft_ServiceOfAnotherProperty_Throws()
    {
        var service = NewService(defaultUnitPrice: 100_000, propertyId: Guid.NewGuid());

        var ex = Assert.Throws<DomainException>(() => NewDraft([], new LeaseUtilityServiceSelection(service, null, 1)));

        Assert.Equal($"Utility service '{service.Id}' must belong to the property of the lease's room", ex.Message);
    }

    [Fact]
    public void CreateDraft_SameServiceTwice_ThrowsConflict()
    {
        var service = NewService(defaultUnitPrice: 100_000);

        var ex = Assert.Throws<DomainException>(() => NewDraft(
            [], new LeaseUtilityServiceSelection(service, null, 1), new LeaseUtilityServiceSelection(service, null, 1)));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Theory]
    [InlineData(UtilityBillingMethod.Metered)]
    [InlineData(UtilityBillingMethod.PerTenant)]
    public void CreateDraft_QuantityOnNonFixedService_Throws(UtilityBillingMethod billingMethod)
    {
        var service = NewService(defaultUnitPrice: 15_000, billingMethod: billingMethod);

        Assert.Throws<DomainException>(() => NewDraft([], new LeaseUtilityServiceSelection(service, null, 2)));
    }

    [Theory]
    [InlineData(UtilityBillingMethod.Metered)]
    [InlineData(UtilityBillingMethod.PerTenant)]
    public void CreateDraft_DefaultQuantityOnNonFixedService_Attaches(UtilityBillingMethod billingMethod)
    {
        var service = NewService(defaultUnitPrice: 15_000, billingMethod: billingMethod);

        var lease = NewDraft([], new LeaseUtilityServiceSelection(service, null, 1));

        Assert.Equal(1, Assert.Single(lease.UtilityServices).Quantity);
    }

    [Fact]
    public void UpsertUtilityService_New_AttachesThenAppliesChange()
    {
        var lease = NewLease(LeaseStatus.Active);
        var service = NewService(defaultUnitPrice: 100_000);

        var attached = lease.UpsertUtilityService(
            service, new LeaseUtilityServiceChange { UnitPriceOverride = 80_000, Quantity = 3 }, TestLeases.RoomOf(lease), ActorId);

        Assert.Same(attached, Assert.Single(lease.UtilityServices));
        Assert.Equal((80_000m, 3, true), (attached.EffectiveUnitPrice(service), attached.Quantity, attached.IsActive));
    }

    [Fact]
    public void UpsertUtilityService_Existing_ChangesOnlyTheSetFields()
    {
        var service = NewService(defaultUnitPrice: 100_000);
        var lease = NewDraft([], new LeaseUtilityServiceSelection(service, UnitPriceOverride: 90_000, Quantity: 2));
        var attached = Assert.Single(lease.UtilityServices);

        lease.UpsertUtilityService(service, new LeaseUtilityServiceChange { IsActive = false }, TestLeases.RoomOf(lease), ActorId);

        Assert.Single(lease.UtilityServices);
        Assert.Equal((90_000m, 2, false), (attached.EffectiveUnitPrice(service), attached.Quantity, attached.IsActive));
    }

    [Fact]
    public void UpsertUtilityService_UnitPriceOverrideSetToNull_FallsBackToDefaultPrice()
    {
        var service = NewService(defaultUnitPrice: 100_000);
        var lease = NewDraft([], new LeaseUtilityServiceSelection(service, UnitPriceOverride: 90_000, Quantity: 1));
        var attached = Assert.Single(lease.UtilityServices);

        lease.UpsertUtilityService(service, new LeaseUtilityServiceChange { UnitPriceOverride = null }, TestLeases.RoomOf(lease), ActorId);

        Assert.Equal(((decimal?)null, 100_000m), (attached.UnitPriceOverride, attached.EffectiveUnitPrice(service)));
    }

    [Fact]
    public void UpsertUtilityService_NegativeUnitPriceOverride_ThrowsAndKeepsPrice()
    {
        var service = NewService(defaultUnitPrice: 100_000);
        var lease = NewDraft([], new LeaseUtilityServiceSelection(service, UnitPriceOverride: 90_000, Quantity: 1));
        var attached = Assert.Single(lease.UtilityServices);

        var ex = Assert.Throws<DomainException>(() =>
            lease.UpsertUtilityService(service, new LeaseUtilityServiceChange { UnitPriceOverride = -1 }, TestLeases.RoomOf(lease), ActorId));

        Assert.Equal(("UnitPriceOverride must not be negative", DomainErrorKind.Validation), (ex.Message, ex.Kind));
        Assert.Equal(90_000m, attached.EffectiveUnitPrice(service));
    }

    [Fact]
    public void UpsertUtilityService_ServiceOfAnotherProperty_Throws()
    {
        var lease = NewLease(LeaseStatus.Draft);
        var service = NewService(defaultUnitPrice: 100_000, propertyId: Guid.NewGuid());

        Assert.Throws<DomainException>(() => lease.UpsertUtilityService(service, new LeaseUtilityServiceChange(), TestLeases.RoomOf(lease), ActorId));
    }

    [Theory]
    [InlineData(LeaseStatus.Expired)]
    [InlineData(LeaseStatus.Terminated)]
    public void UpsertUtilityService_ClosedLease_ThrowsConflict(LeaseStatus status)
    {
        var lease = NewLease(status);
        var service = NewService(defaultUnitPrice: 100_000);

        var ex = Assert.Throws<DomainException>(() =>
            lease.UpsertUtilityService(service, new LeaseUtilityServiceChange(), TestLeases.RoomOf(lease), ActorId));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void RemoveUtilityService_Draft_Removes()
    {
        var service = NewService(defaultUnitPrice: 100_000);
        var lease = NewDraft([], new LeaseUtilityServiceSelection(service, null, 1));

        lease.RemoveUtilityService(service.Id);

        Assert.Empty(lease.UtilityServices);
    }

    [Fact]
    public void CreateDraft_EndDateNotAfterStartDate_Throws()
    {
        var ex = Assert.Throws<DomainException>(() => Lease.CreateDraft(
            Guid.NewGuid(), TestRooms.New(), null, "HD-1", StartDate, StartDate, 1, 1, [], NoUsers, [], Now, ActorId));

        Assert.Equal("EndDate must be after StartDate", ex.Message);
    }

    [Theory]
    [InlineData(0, 1, "MonthlyRent must be greater than 0")]
    [InlineData(1, -1, "DepositAmount must not be negative")]
    public void CreateDraft_InvalidAmounts_Throws(decimal monthlyRent, decimal depositAmount, string message)
    {
        var ex = Assert.Throws<DomainException>(() => Lease.CreateDraft(
            Guid.NewGuid(), TestRooms.New(), null, "HD-1", StartDate, EndDate, monthlyRent, depositAmount,
            [], NoUsers, [], Now, ActorId));

        Assert.Equal(message, ex.Message);
    }

    [Fact]
    public void Expire_BeforeEndDatePassed_ThrowsConflictAndKeepsLeaseActive()
    {
        var lease = NewLease(LeaseStatus.Active);

        var ex = Assert.Throws<DomainException>(() => lease.Expire(Now, EndDate));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(LeaseStatus.Active, lease.Status);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void IsDueToExpire_OnlyAfterEndDate(int todayOffsetFromEndDate, bool expected)
    {
        var lease = NewLease(LeaseStatus.Active);

        Assert.Equal(expected, lease.IsDueToExpire(EndDate.AddDays(-todayOffsetFromEndDate)));
    }

    [Fact]
    public void Update_TenantChangesWithoutAdditionOrPromotion_HasNoPendingChanges()
    {
        var tenant = NewTenant();
        var lease = NewLease(LeaseStatus.Draft, tenant);

        lease.Update(lease.CurrentTerms, [new TenantChange { TenantId = Of(lease, tenant).Id, IsDeleted = true }], NoUsers, TestLeases.RoomOf(lease), Today, ActorId);

        Assert.False(lease.HasPendingTenantChanges);
    }

    [Fact]
    public void Update_TenantAddition_IsAppliedOnlyByApplyPendingTenantChanges()
    {
        var lease = NewLease(LeaseStatus.Draft);
        var user = NewUser();

        lease.Update(lease.CurrentTerms, [new TenantChange { UserId = user.Id }], UsersOf(user), TestLeases.RoomOf(lease), Today, ActorId);

        Assert.True(lease.HasPendingTenantChanges);
        Assert.Empty(lease.Tenants);

        lease.ApplyPendingTenantChanges();

        Assert.False(lease.HasPendingTenantChanges);
        Assert.Equal((user.Id, ActorId), (Assert.Single(lease.Tenants).UserId, lease.Tenants.Single().CreatedBy));
    }

    [Fact]
    public void ApplyPendingTenantChanges_WithoutUpdate_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => NewLease(LeaseStatus.Draft).ApplyPendingTenantChanges());
    }

    [Fact]
    public void Activate_RecordsHistoryOnTheLease()
    {
        var lease = NewLease(LeaseStatus.Draft, NewTenant(isRepresentative: true));

        TestLeases.Activate(lease, Now, Today, ActorId);

        Assert.Equal([LeaseStatus.Draft, LeaseStatus.Active], lease.StatusHistories.Select(h => h.NewStatus));
    }

    [Fact]
    public void RemoveUtilityService_ActiveLease_ThrowsConflict()
    {
        var lease = NewLease(LeaseStatus.Active);

        var ex = Assert.Throws<DomainException>(() => lease.RemoveUtilityService(Guid.NewGuid()));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void RemoveUtilityService_NotAttached_ThrowsNotFound()
    {
        var lease = NewLease(LeaseStatus.Draft);

        var ex = Assert.Throws<DomainException>(() => lease.RemoveUtilityService(Guid.NewGuid()));

        Assert.Equal(DomainErrorKind.NotFound, ex.Kind);
    }

    private static readonly DateOnly May1 = new(2026, 5, 1);
    private static readonly BillingMonth June = BillingMonth.FromFirstDay(new DateOnly(2026, 6, 1));

    [Fact]
    public void LastDayOfStay_ActiveLease_IsTheEndDate()
    {
        var lease = TestLeases.Active(May1, endDate: new DateOnly(2027, 4, 30));

        Assert.Equal(new DateOnly(2027, 4, 30), lease.LastDayOfStay);
    }

    [Fact]
    public void LastDayOfStay_OpenEndedActiveLease_IsNull()
    {
        Assert.Null(TestLeases.Active(May1).LastDayOfStay);
    }

    [Fact]
    public void LastDayOfStay_ExpiredLease_IsTheEndDate()
    {
        var lease = TestLeases.Active(May1, endDate: new DateOnly(2026, 6, 10));
        TestLeases.Expire(lease);

        Assert.Equal(new DateOnly(2026, 6, 10), lease.LastDayOfStay);
    }

    [Fact]
    public void LastDayOfStay_TerminatedLease_IsTheDayItWasTerminated()
    {
        var lease = TestLeases.Active(May1, endDate: new DateOnly(2026, 12, 31));
        TestLeases.Terminate(lease, new DateOnly(2026, 6, 10));

        Assert.Equal(new DateOnly(2026, 6, 10), lease.LastDayOfStay);
    }

    [Fact]
    public void LastDayOfStay_TenantLeftBeforeTermination_IsStillTheDayItWasTerminated()
    {
        var lease = TestLeases.Active(
            May1, endDate: new DateOnly(2026, 12, 31), tenants: [new(), new(LeftDate: new DateOnly(2026, 5, 20))]);
        TestLeases.Terminate(lease, new DateOnly(2026, 6, 10));

        Assert.Equal(new DateOnly(2026, 6, 10), lease.LastDayOfStay);
    }

    [Fact]
    public void ClosedOn_ExpiredLease_IsTheEndDate()
    {
        var lease = TestLeases.Active(May1, endDate: new DateOnly(2026, 6, 10));
        TestLeases.Expire(lease);

        Assert.Equal(new DateOnly(2026, 6, 10), lease.ClosedOn);
    }

    [Fact]
    public void ClosedOn_TerminatedLease_IsTheUtcDayOfTheTerminationNotTheLeftDate()
    {
        var lease = TestLeases.Active(May1, endDate: new DateOnly(2026, 12, 31));
        lease.Terminate(
            new DateTimeOffset(2026, 6, 10, 23, 30, 0, TimeSpan.FromHours(-2)),
            new DateOnly(2026, 6, 10),
            SentinelActors.System,
            leftDate: new DateOnly(2026, 6, 5),
            "reason");

        Assert.Equal(new DateOnly(2026, 6, 11), lease.ClosedOn);
    }

    [Fact]
    public void ClosedOn_DraftOrActiveLease_IsNull()
    {
        Assert.Null(TestLeases.Draft(May1).ClosedOn);
        Assert.Null(TestLeases.Active(May1).ClosedOn);
    }

    [Theory]
    [InlineData("2026-06-20", null, true)]
    [InlineData("2026-07-01", null, false)]
    [InlineData(null, "2026-05-31", false)]
    [InlineData(null, "2026-06-01", true)]
    public void CountTenantsIn_CountsTenantsWhoLiveThereAtLeastOneDayOfThePeriod(
        string? joinedDate, string? leftDate, bool counted)
    {
        var tenant = new TestLeases.TenantSpec(
            joinedDate is null ? null : DateOnly.Parse(joinedDate),
            leftDate is null ? null : DateOnly.Parse(leftDate));
        var lease = TestLeases.Active(May1, tenants: [new(), tenant]);

        Assert.Equal(counted ? 2 : 1, lease.CountTenantsIn(new BillingPeriod(June.FirstDay, June.LastDay)));
    }
}
