using System.Data.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tenants;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Queries;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BoardingHouse.IntegrationTests.Queries;

public class TenantQueriesIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private static readonly DateOnly Today = new(2026, 12, 26);
    private static readonly DateOnly Start = new(2026, 1, 1);

    private readonly List<object> _entities = [];
    private Organization _organization = null!;
    private Property _propertyA = null!;
    private Property _propertyB = null!;

    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();
        _organization = AddOrganization("Org X");
        _propertyA = AddProperty(_organization, "Khu A");
        _propertyB = AddProperty(_organization, "Khu B");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData(LeaseStatus.Active, 0, null, TenantStayStatus.Current)]
    [InlineData(LeaseStatus.Active, -30, 0, TenantStayStatus.Current)]
    [InlineData(LeaseStatus.Active, -30, -1, TenantStayStatus.Past)]
    [InlineData(LeaseStatus.Active, 1, null, TenantStayStatus.Upcoming)]
    [InlineData(LeaseStatus.Draft, -30, null, TenantStayStatus.Upcoming)]
    [InlineData(LeaseStatus.Expired, -30, -1, TenantStayStatus.Past)]
    [InlineData(LeaseStatus.Terminated, -30, 0, TenantStayStatus.Past)]
    public async Task SearchAsync_StatusFollowsLeaseAndDates(
        LeaseStatus leaseStatus, int joinedOffset, int? leftOffset, TenantStayStatus expected)
    {
        var joined = Today.AddDays(joinedOffset);
        DateOnly? left = leftOffset is { } offset ? Today.AddDays(offset) : null;
        var lease = AddLease(AddRoom(_propertyA, "101"), leaseStatus);
        AddTenant(lease, AddUser("An"), joined, left);
        await SaveAsync();

        var tenant = Assert.Single((await SearchAsync()).Items);

        Assert.Equal(expected, tenant.Status);
        var stay = Assert.Single(tenant.Stays);
        Assert.Equal((joined, left), (stay.JoinedDate, stay.LeftDate));
        foreach (var status in Enum.GetValues<TenantStayStatus>())
        {
            Assert.Equal(status == expected ? 1 : 0, (await SearchAsync(new() { Status = status })).TotalItems);
        }
    }

    [Fact]
    public async Task SearchAsync_JoinedDateMissing_UsesLeaseStartDate()
    {
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Draft), AddUser("An"), joined: null);
        await SaveAsync();

        Assert.Equal(Start, Assert.Single(Assert.Single((await SearchAsync()).Items).Stays).JoinedDate);
    }

    [Fact]
    public async Task SearchAsync_MovedToAnotherRoom_ShowsAndMatchesOnlyTheCurrentRoom()
    {
        var user = AddUser("An");
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Expired), user, Start, new(2026, 6, 1));
        AddTenant(AddLease(AddRoom(_propertyA, "205"), LeaseStatus.Active), user, new(2026, 6, 2));
        await SaveAsync();

        var tenant = Assert.Single((await SearchAsync(new() { Search = "205" })).Items);

        Assert.Equal(TenantStayStatus.Current, tenant.Status);
        Assert.Equal("205", Assert.Single(tenant.Stays).RoomNumber);
        Assert.Empty((await SearchAsync(new() { Search = "101" })).Items);
    }

    [Fact]
    public async Task SearchAsync_RentsTwoRooms_IsOneRowWithTwoStaysLatestFirst()
    {
        var user = AddUser("An");
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Active), user, Start);
        AddTenant(AddLease(AddRoom(_propertyB, "205"), LeaseStatus.Active), user, new(2026, 6, 2));
        await SaveAsync();

        var page = await SearchAsync();

        Assert.Equal(1, page.TotalItems);
        Assert.Equal(["205", "101"], Assert.Single(page.Items).Stays.Select(s => s.RoomNumber));
    }

    [Fact]
    public async Task SearchAsync_MovedOut_ShowsOnlyTheLatestStay()
    {
        var user = AddUser("An");
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Expired), user, Start, new(2026, 3, 1));
        AddTenant(AddLease(AddRoom(_propertyA, "205"), LeaseStatus.Expired), user, new(2026, 3, 2), new(2026, 9, 1));
        await SaveAsync();

        Assert.Equal("205", Assert.Single(Assert.Single((await SearchAsync()).Items).Stays).RoomNumber);
    }

    [Fact]
    public async Task SearchAsync_SeveralPastStaysLeftOnTheSameDay_ShowsOne()
    {
        var user = AddUser("An");
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Expired), user, Start, new(2026, 3, 1));
        AddTenant(AddLease(AddRoom(_propertyA, "205"), LeaseStatus.Expired), user, Start, new(2026, 3, 1));
        await SaveAsync();

        Assert.Single(Assert.Single((await SearchAsync()).Items).Stays);
    }

    [Fact]
    public async Task SearchAsync_LeaseCancelledBeforeItStarted_DoesNotHideTheRealStay()
    {
        var start = Today.AddDays(30);
        var stayed = AddUser("An");
        var neverStayed = AddUser("Binh");
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Expired), stayed, Start, new(2026, 6, 1));
        var cancelled = AddLease(AddRoom(_propertyA, "205"), LeaseStatus.Terminated, start, terminatedOn: Today);
        AddTenant(cancelled, stayed, start, start);
        AddTenant(cancelled, neverStayed, start, start);
        await SaveAsync();

        var items = (await SearchAsync(new() { Status = TenantStayStatus.Past })).Items;

        Assert.Equal(["101", "205"], items.Select(i => Assert.Single(i.Stays).RoomNumber));
        Assert.All(items, i => Assert.Equal(TenantStayStatus.Past, i.Status));
    }

    [Fact]
    public async Task SearchAsync_LeftAndRejoinedToday_StaysHaveTheirOwnId()
    {
        var user = AddUser("An");
        var lease = AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Active);
        AddTenant(lease, user, Start, Today);
        AddTenant(lease, user, Today);
        await SaveAsync();

        var stays = Assert.Single((await SearchAsync()).Items).Stays;

        Assert.Equal(2, stays.Select(s => s.LeaseTenantId).Distinct().Count());
    }

    [Fact]
    public async Task SearchAsync_PropertyFilter_NarrowsStaysBeforeTheStatus()
    {
        var user = AddUser("An");
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Expired), user, Start, new(2026, 6, 1));
        AddTenant(AddLease(AddRoom(_propertyB, "205"), LeaseStatus.Active), user, new(2026, 6, 2));
        await SaveAsync();

        var inA = Assert.Single((await SearchAsync(new() { PropertyId = _propertyA.Id })).Items);

        Assert.Equal(TenantStayStatus.Past, inA.Status);
        Assert.Equal("101", Assert.Single(inA.Stays).RoomNumber);
        Assert.Equal(TenantStayStatus.Current, Assert.Single((await SearchAsync()).Items).Status);
    }

    [Fact]
    public async Task SearchAsync_StaysInOtherOrganizations_AreNeitherShownNorCounted()
    {
        var other = AddOrganization("Org Y");
        var user = AddUser("An");
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Expired), user, Start, new(2026, 6, 1));
        AddTenant(AddLease(AddRoom(AddProperty(other, "Khu Y"), "205"), LeaseStatus.Active, organization: other), user, Start);
        await SaveAsync();

        var tenant = Assert.Single((await SearchAsync()).Items);
        Assert.Equal(TenantStayStatus.Past, tenant.Status);
        Assert.Equal(_organization.Id, Assert.Single(tenant.Stays).OrganizationId);
        Assert.Empty((await SearchAsync(new() { Search = "205" })).Items);

        await using var context = fixture.CreateContext();
        var allowed = await new TenantQueries(context).SearchAsync(
            new(), organizationId: null, new HashSet<Guid> { _organization.Id }, Today);
        Assert.Equal(TenantStayStatus.Past, Assert.Single(allowed.Items).Status);
        var none = await new TenantQueries(context).SearchAsync(new(), organizationId: null, new HashSet<Guid>(), Today);
        Assert.Empty(none.Items);
    }

    [Fact]
    public async Task SearchAsync_DeletedRows_AreIgnored_ButADeletedRoomStillShows()
    {
        var deleted = new { DeletedAt = (DateTimeOffset?)DateTimeOffset.UnixEpoch, DeletedBy = (Guid?)SentinelActors.System };
        var room = TestEntities.Set(AddRoom(_propertyA, "101"), deleted);
        AddTenant(AddLease(room, LeaseStatus.Expired), AddUser("Shown"), Start, new(2026, 6, 1));
        AddTenant(AddLease(room, LeaseStatus.Active), TestEntities.Set(AddUser("Deleted user"), deleted), Start);
        AddTenant(TestEntities.Set(AddLease(room, LeaseStatus.Draft), deleted), AddUser("Deleted lease"), Start);
        TestEntities.Set(AddTenant(AddLease(room, LeaseStatus.Draft), AddUser("Deleted tenant"), Start), deleted);
        AddUser("No lease");
        await SaveAsync();

        var tenant = Assert.Single((await SearchAsync()).Items);

        Assert.Equal("Shown", tenant.FullName);
        Assert.Equal(("101", "Khu A"), (Assert.Single(tenant.Stays).RoomNumber, tenant.Stays[0].PropertyName));
    }

    [Fact]
    public async Task SearchAsync_LockedUser_IsListedAsInactive()
    {
        AddTenant(AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Active), TestEntities.Set(AddUser("An"), new { IsActive = false }), Start);
        await SaveAsync();

        Assert.False(Assert.Single((await SearchAsync()).Items).IsActive);
    }

    [Theory]
    [InlineData("van a", "Nguyen Van An")]
    [InlineData("AN@TEST", "Nguyen Van An")]
    [InlineData("0912", "Nguyen Van An")]
    [InlineData("+84912", "Nguyen Van An")]
    [InlineData("a101", "Nguyen Van An")]
    [InlineData(" A101 ", "Nguyen Van An")]
    [InlineData("A10", null)]
    [InlineData("%", "100% Binh_")]
    [InlineData("_", "100% Binh_")]
    public async Task SearchAsync_Search_MatchesNameEmailPhoneOrExactRoom(string search, string? expected)
    {
        var an = TestEntities.Set(AddUser("Nguyen Van An"), new { Email = "an@test.com", Phone = "0912345678" });
        var binh = TestEntities.Set(AddUser("100% Binh_"), new { Email = "binh@test.com", Phone = "0387654321" });
        AddTenant(AddLease(AddRoom(_propertyA, "A101"), LeaseStatus.Active), an, Start);
        AddTenant(AddLease(AddRoom(_propertyA, "B202"), LeaseStatus.Active), binh, Start);
        await SaveAsync();

        var names = (await SearchAsync(new() { Search = search })).Items.Select(i => i.FullName);

        Assert.Equal(expected is null ? [] : [expected], names);
    }

    [Fact]
    public async Task SearchAsync_SortsByNameAscending_AndPagesTenantsWithTheSameName()
    {
        var lease = AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Active);
        foreach (var name in new[] { "Binh", "An", "An", "An", "An" })
        {
            AddTenant(lease, AddUser(name), Start);
        }

        await SaveAsync();

        var pages = new List<TenantListItemResponse>();
        for (var page = 1; page <= 3; page++)
        {
            pages.AddRange((await SearchAsync(new() { Page = page, PageSize = 2 })).Items);
        }

        Assert.Equal(5, pages.Select(i => i.Id).Distinct().Count());
        Assert.Equal(["An", "An", "An", "An", "Binh"], pages.Select(i => i.FullName));
    }

    [Fact]
    public async Task SearchAsync_ReadsTenantsAndStaysInOneStatement_WhateverTheTenantCount()
    {
        var lease = AddLease(AddRoom(_propertyA, "101"), LeaseStatus.Active);
        for (var i = 0; i < 5; i++)
        {
            AddTenant(lease, AddUser($"Tenant {i}"), Start);
        }

        await SaveAsync();

        const int countAndPage = 2;
        Assert.Equal(countAndPage, await CountQueriesAsync(pageSize: 1));
        Assert.Equal(countAndPage, await CountQueriesAsync(pageSize: 5));
    }

    private async Task<PagedResult<TenantListItemResponse>> SearchAsync(TenantListQuery? query = null)
    {
        await using var context = fixture.CreateContext();
        return await new TenantQueries(context).SearchAsync(
            query ?? new(), _organization.Id, allowedOrganizationIds: null, Today);
    }

    private async Task<int> CountQueriesAsync(int pageSize)
    {
        var counter = new CommandCounter();
        await using var context = fixture.CreateContext(counter);

        var page = await new TenantQueries(context).SearchAsync(
            new() { PageSize = pageSize }, _organization.Id, allowedOrganizationIds: null, Today);

        Assert.Equal(pageSize, page.Items.Count);
        return counter.Count;
    }

    private async Task SaveAsync()
    {
        await using var context = fixture.CreateContext();
        context.AddRange(_entities);
        await context.SaveChangesAsync();
    }

    private T Add<T>(T entity) where T : class
    {
        _entities.Add(entity);
        return entity;
    }

    private Organization AddOrganization(string name) =>
        Add(TestEntities.New<Organization>(new { Name = name, CreatedBy = SentinelActors.System }));

    private Property AddProperty(Organization organization, string name) =>
        Add(TestEntities.New<Property>(new { OrganizationId = organization.Id, Name = name, CreatedBy = SentinelActors.System }));

    private Room AddRoom(Property property, string roomNumber) => Add(TestRooms.New(property.Id, roomNumber));

    private User AddUser(string fullName) => Add(TestEntities.New<User>(new
    {
        FullName = fullName,
        Email = $"user-{_entities.Count}@example.org",
        PasswordHash = "hash",
        IsActive = true,
        CreatedBy = SentinelActors.System
    }));

    private Lease AddLease(
        Room room, LeaseStatus status, DateOnly? start = null, DateOnly? terminatedOn = null, Organization? organization = null) =>
        Add(TestEntities.New<Lease>(new
        {
            OrganizationId = (organization ?? _organization).Id,
            RoomId = room.Id,
            LeaseCode = $"L-{Guid.NewGuid():N}"[..20],
            StartDate = start ?? Start,
            EndDate = status == LeaseStatus.Expired ? Today.AddDays(-1) : (DateOnly?)null,
            MonthlyRent = 3_000_000m,
            DepositAmount = 0m,
            Status = status,
            TerminatedAt = status == LeaseStatus.Terminated
                ? new DateTimeOffset((terminatedOn ?? Today).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
                : (DateTimeOffset?)null,
            CreatedBy = SentinelActors.System
        }));

    private LeaseTenant AddTenant(Lease lease, User user, DateOnly? joined, DateOnly? left = null) =>
        Add(TestEntities.Set(
            new LeaseTenant(lease.Id, user.Id, isRepresentative: false, joined, SentinelActors.System), new { LeftDate = left }));

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
