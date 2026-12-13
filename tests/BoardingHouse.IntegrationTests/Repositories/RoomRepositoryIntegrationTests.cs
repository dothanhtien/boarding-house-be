using Microsoft.EntityFrameworkCore;
using BoardingHouse.IntegrationTests.Fixtures;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.IntegrationTests.Repositories;

public class RoomRepositoryIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetAggregateForUpdateAsync_LoadsAmenitiesAndMediaWithAsset()
    {
        Guid roomId;
        await using (var seed = fixture.CreateContext())
        {
            var organization = TestEntities.New<Organization>(new { Name = "Org", CreatedBy = SentinelActors.System });
            var property = TestEntities.New<Property>(new { OrganizationId = organization.Id, Name = "Property", CreatedBy = SentinelActors.System });
            seed.AddRange(organization, property);
            var room = AddRoom(seed, property, "101");
            room.ApplyAmenityChanges([new AmenityChange { Name = "Fan" }], SentinelActors.System);
            var mediaAsset = TestEntities.New<MediaAsset>(new
            {
                FileName = "photo.png",
                StorageProvider = StorageProvider.Cloudinary,
                StorageKey = $"test/{Guid.NewGuid():N}",
                FileUrl = "https://storage.test/photo.png",
                MimeType = "image/png",
                FileSize = 16,
                EntityType = MediaAssetEntityType.RoomMedia,
                CreatedBy = SentinelActors.System
            });
            seed.MediaAssets.Add(mediaAsset);
            room.AddMedia([mediaAsset], SentinelActors.System);
            await seed.SaveChangesAsync();
            roomId = room.Id;
        }

        await using var context = fixture.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (loaded, organizationId) = (await new RoomRepository(context).GetAggregateForUpdateAsync(roomId))!;

        Assert.NotEqual(Guid.Empty, organizationId);
        Assert.Equal("Fan", Assert.Single(loaded.Amenities).Name);
        Assert.NotNull(Assert.Single(loaded.Media).MediaAsset);
    }

    private static Room AddRoom(AppDbContext context, Property property, string roomNumber)
    {
        var room = TestRooms.New(propertyId: property.Id, roomNumber: roomNumber);
        context.Rooms.Add(room);
        return room;
    }
}
