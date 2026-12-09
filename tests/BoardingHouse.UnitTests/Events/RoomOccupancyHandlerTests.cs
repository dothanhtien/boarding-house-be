using BoardingHouse.Application.Common;
using BoardingHouse.Application.Events;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities;
using BoardingHouse.Domain.Entities.Enums;
using BoardingHouse.UnitTests.Common;
using Moq;

namespace BoardingHouse.UnitTests.Events;

public class RoomOccupancyHandlerTests
{
    private readonly Mock<IRoomRepository> _roomRepository = new();
    private readonly RoomOccupancyHandler _handler;

    public RoomOccupancyHandlerTests() => _handler = new RoomOccupancyHandler(_roomRepository.Object);

    private Room SetupRoom(RoomStatus status)
    {
        var room = TestRooms.New();
        TestEntities.Set(room, new { RoomStatus = status });
        _roomRepository
            .Setup(r => r.GetByIdWithOrganizationIdForUpdateAsync(room.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EntityWithOrganizationId<Room>(room, Guid.NewGuid()));
        return room;
    }

    [Fact]
    public async Task LeaseActivated_OccupiesTheRoom()
    {
        var room = SetupRoom(RoomStatus.Available);

        await _handler.HandleAsync(new LeaseActivated(Guid.NewGuid(), room.Id), CancellationToken.None);

        Assert.Equal(RoomStatus.Occupied, room.RoomStatus);
    }

    [Fact]
    public async Task LeaseActivated_RoomUnderMaintenance_ThrowsConflict()
    {
        var room = SetupRoom(RoomStatus.Maintenance);

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => _handler.HandleAsync(new LeaseActivated(Guid.NewGuid(), room.Id), CancellationToken.None));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal("Room is under maintenance", ex.Message);
        Assert.Equal(RoomStatus.Maintenance, room.RoomStatus);
    }

    [Fact]
    public async Task LeaseEnded_FreesTheRoom()
    {
        var room = SetupRoom(RoomStatus.Occupied);

        await _handler.HandleAsync(new LeaseEnded(Guid.NewGuid(), room.Id), CancellationToken.None);

        Assert.Equal(RoomStatus.Available, room.RoomStatus);
    }

    [Fact]
    public async Task LeaseEnded_RoomUnderMaintenance_StaysUnderMaintenance()
    {
        var room = SetupRoom(RoomStatus.Maintenance);

        await _handler.HandleAsync(new LeaseEnded(Guid.NewGuid(), room.Id), CancellationToken.None);

        Assert.Equal(RoomStatus.Maintenance, room.RoomStatus);
    }

    [Fact]
    public async Task LeaseEnded_RoomGone_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _handler.HandleAsync(new LeaseEnded(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None));
    }
}
