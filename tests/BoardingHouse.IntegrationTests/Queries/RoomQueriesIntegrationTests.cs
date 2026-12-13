using System.Data.Common;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore.Diagnostics;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Application.DTOs.Rooms;
using BoardingHouse.Infrastructure.Queries;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.IntegrationTests.Queries;

public class RoomQueriesIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetAsync_CurrentPhotos_AreTheLatestEntryWithLivePhotos()
    {
        Guid roomId, assetId, deskId, photographedId;
        await using (var context = fixture.CreateContext())
        {
            var room = AddRoom(context, "101");
            var asset = AddAsset(context, room, "Bed");
            var photographed = AddHistory(context, asset, AssetCondition.Good, T0);
            AddPhoto(context, photographed);
            var onlyDeletedPhoto = AddHistory(context, asset, AssetCondition.Damaged, T0.AddDays(1));
            AddPhoto(context, onlyDeletedPhoto, deleted: true);
            AddHistory(context, asset, AssetCondition.Broken, T0.AddDays(2));
            var desk = AddAsset(context, room, "Desk");
            await context.SaveChangesAsync();

            (roomId, assetId, deskId, photographedId) = (room.Id, asset.Id, desk.Id, photographed.Id);
        }

        var assets = await GetAssetsAsync(roomId);

        Assert.Equal(["Bed", "Desk"], assets.Select(a => a.Name));
        Assert.Null(assets.Single(a => a.Id == deskId).CurrentPhotos);
        var current = assets.Single(a => a.Id == assetId).CurrentPhotos;
        Assert.NotNull(current);
        Assert.Equal(photographedId, current.ConditionHistoryId);
        Assert.False(current.IsLatest);
        Assert.StartsWith("https://storage.test/test/", Assert.Single(current.Media).Url);
    }

    [Fact]
    public async Task GetAsync_LatestEntryHasPhotos_IsLatest()
    {
        Guid roomId;
        await using (var context = fixture.CreateContext())
        {
            var room = AddRoom(context, "101");
            var asset = AddAsset(context, room, "Bed");
            AddPhoto(context, AddHistory(context, asset, AssetCondition.Good, T0));
            AddPhoto(context, AddHistory(context, asset, AssetCondition.Damaged, T0.AddDays(1)));
            await context.SaveChangesAsync();
            roomId = room.Id;
        }

        var current = Assert.Single(await GetAssetsAsync(roomId)).CurrentPhotos;

        Assert.NotNull(current);
        Assert.Equal(AssetCondition.Damaged, current.Condition);
        Assert.True(current.IsLatest);
    }

    [Fact]
    public async Task GetAsync_SameNumberOfQueriesWhateverTheAssetCount()
    {
        var oneAsset = await SeedRoomWithPhotographedAssetsAsync("101", 1);
        var manyAssets = await SeedRoomWithPhotographedAssetsAsync("102", 5);

        Assert.Equal(await CountQueriesAsync(oneAsset, 1), await CountQueriesAsync(manyAssets, 5));
    }

    [Fact]
    public async Task GetAsync_SameChangedAt_TieBrokenById()
    {
        Guid roomId, photographedId;
        await using (var context = fixture.CreateContext())
        {
            var room = AddRoom(context, "101");
            var asset = AddAsset(context, room, "Bed");
            var first = AddHistory(context, asset, AssetCondition.Good, T0);
            var second = AddHistory(context, asset, AssetCondition.Damaged, T0);
            var photographed = first.Id.CompareTo(second.Id) < 0 ? first : second;
            AddPhoto(context, photographed);
            await context.SaveChangesAsync();

            (roomId, photographedId) = (room.Id, photographed.Id);
        }

        var current = Assert.Single(await GetAssetsAsync(roomId)).CurrentPhotos;

        Assert.NotNull(current);
        Assert.Equal(photographedId, current.ConditionHistoryId);
        Assert.False(current.IsLatest);
    }

    private async Task<List<RoomDetailsAssetResponse>> GetAssetsAsync(Guid roomId)
    {
        await using var context = fixture.CreateContext();
        var room = await new RoomQueries(context, new FakeStorageProvider()).GetAsync(roomId);
        Assert.NotNull(room);
        return room.Assets;
    }

    private async Task<int> CountQueriesAsync(Guid roomId, int assetCount)
    {
        var counter = new CommandCounter();
        await using var context = fixture.CreateContext(counter);

        var room = await new RoomQueries(context, new FakeStorageProvider()).GetAsync(roomId);

        Assert.NotNull(room);
        Assert.Equal(assetCount, room.Assets.Count(a => a.CurrentPhotos is not null));
        return counter.Count;
    }

    private async Task<Guid> SeedRoomWithPhotographedAssetsAsync(string roomNumber, int assetCount)
    {
        await using var context = fixture.CreateContext();
        var room = AddRoom(context, roomNumber);
        for (var i = 0; i < assetCount; i++)
        {
            AddPhoto(context, AddHistory(context, AddAsset(context, room, $"Asset {i}"), AssetCondition.Good, T0));
        }

        await context.SaveChangesAsync();
        return room.Id;
    }

    private static Room AddRoom(AppDbContext context, string roomNumber)
    {
        var organization = TestEntities.New<Organization>(new { Name = $"Org {roomNumber}", CreatedBy = SentinelActors.System });
        var property = TestEntities.New<Property>(new { OrganizationId = organization.Id, Name = $"Property {roomNumber}", CreatedBy = SentinelActors.System });
        var room = TestRooms.New(propertyId: property.Id, roomNumber: roomNumber);
        context.AddRange(organization, property, room);
        return room;
    }

    private static RoomAsset AddAsset(AppDbContext context, Room room, string name)
    {
        // The initial history entry Create returns is left out: each test adds the entries it needs
        var (asset, _) = RoomAsset.Create(
            Guid.NewGuid(), room.Id, name, quantity: 1, purchaseDate: null, purchaseUnitPrice: null, note: null,
            photos: [], SentinelActors.System, T0);
        context.RoomAssets.Add(asset);
        return asset;
    }

    private static RoomAssetConditionHistory AddHistory(
        AppDbContext context, RoomAsset asset, AssetCondition condition, DateTimeOffset changedAt)
    {
        var history = new RoomAssetConditionHistory(
            asset.Id, oldCondition: null, condition, note: null, photos: [], SentinelActors.System, changedAt);
        context.RoomAssetConditionHistories.Add(history);
        return history;
    }

    private static void AddPhoto(AppDbContext context, RoomAssetConditionHistory history, bool deleted = false)
    {
        var mediaAsset = TestEntities.New<MediaAsset>(new
        {
            FileName = "photo.png",
            StorageProvider = StorageProvider.Cloudinary,
            StorageKey = $"test/{Guid.NewGuid():N}",
            FileUrl = "https://storage.test/photo.png",
            MimeType = "image/png",
            FileSize = 16,
            EntityType = MediaAssetEntityType.RoomAssetConditionPhoto,
            CreatedBy = SentinelActors.System
        });
        context.MediaAssets.Add(mediaAsset);
        context.RoomAssetConditionHistoryMedia.Add(
            TestEntities.Set(
                new RoomAssetConditionHistoryMedia(history.Id, mediaAsset, sortOrder: 0, SentinelActors.System),
                new { DeletedAt = deleted ? T0 : (DateTimeOffset?)null, DeletedBy = deleted ? SentinelActors.System : (Guid?)null }));
    }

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
