using BoardingHouse.IntegrationTests.Fixtures;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Queries;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.IntegrationTests.Queries;

public class UtilityQueriesIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private static readonly DateOnly Month = new(2026, 10, 1);

    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SearchReadingRoomsAsync_CountsTheMonthsReadingsAndThoseOnMeteredServices()
    {
        var propertyId = await SeedAsync();

        var rooms = await SearchAsync(propertyId, recorded: null);

        Assert.Equal(["101", "102", "103"], rooms.Select(r => r.RoomNumber));
        Assert.Equal([2, 2, 0], rooms.Select(r => r.RecordedCount));
        // 102's reading of the inactive service counts as an extra meter
        Assert.Equal([2, 3, 2], rooms.Select(r => r.MeterCount));
    }

    [Fact]
    public async Task SearchReadingRoomsAsync_FiltersOnRecorded()
    {
        var propertyId = await SeedAsync();

        var rooms = await SearchAsync(propertyId, recorded: false);

        Assert.Equal(["102", "103"], rooms.Select(r => r.RoomNumber));
    }

    private async Task<List<UtilityReadingRoomListItemResponse>> SearchAsync(Guid propertyId, bool? recorded)
    {
        await using var context = fixture.CreateContext();
        var paged = await new UtilityQueries(context, new FakeStorageProvider()).SearchReadingRoomsAsync(
            propertyId, new UtilityReadingRoomListQuery { ReadingMonth = Month, Recorded = recorded });
        return paged.Items.ToList();
    }

    // 101: both meters recorded · 102: one meter, plus a reading of an inactive service and one of last month ·
    // 103: nothing
    private async Task<Guid> SeedAsync()
    {
        await using var context = fixture.CreateContext();
        var organization = TestEntities.New<Organization>(new { Name = "Org", CreatedBy = SentinelActors.System });
        var property = TestEntities.New<Property>(new { OrganizationId = organization.Id, Name = "Property", CreatedBy = SentinelActors.System });
        context.AddRange(organization, property);

        var electricity = AddService(context, property, "Electricity");
        var water = AddService(context, property, "Water");
        var retired = AddService(context, property, "Gas");
        TestEntities.Set(retired, new { IsActive = false });

        var room101 = AddRoom(context, property, "101");
        var room102 = AddRoom(context, property, "102");
        AddRoom(context, property, "103");

        AddReading(context, room101, electricity, Month);
        AddReading(context, room101, water, Month);
        AddReading(context, room102, electricity, Month);
        AddReading(context, room102, retired, Month);
        AddReading(context, room102, water, Month.AddMonths(-1));

        await context.SaveChangesAsync();
        return property.Id;
    }

    private static UtilityService AddService(AppDbContext context, Property property, string name)
    {
        var service = TestEntities.New<UtilityService>(new
        {
            PropertyId = property.Id,
            Name = name,
            Unit = "unit",
            BillingMethod = UtilityBillingMethod.Metered,
            CreatedBy = SentinelActors.System
        });
        context.UtilityServices.Add(service);
        return service;
    }

    private static Room AddRoom(AppDbContext context, Property property, string roomNumber)
    {
        var room = TestRooms.New(propertyId: property.Id, roomNumber: roomNumber);
        context.Rooms.Add(room);
        return room;
    }

    private static void AddReading(AppDbContext context, Room room, UtilityService service, DateOnly readingMonth) =>
        context.UtilityReadings.Add(UtilityReading.Record(
            room.Id, service.Id, UtilityReadingType.Periodic, readOn: readingMonth, BillingMonth.FromFirstDay(readingMonth),
            latest: null, latestPeriodicMonth: null, BilledLeaseResolution.Billed(null), initialPreviousValue: null,
            currentValue: 10, DateTimeOffset.UtcNow, SentinelActors.System));
}
