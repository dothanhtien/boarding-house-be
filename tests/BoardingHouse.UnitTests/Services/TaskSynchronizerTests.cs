using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Api.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.UnitTests.Services;

public class TaskSynchronizerTests
{
    private const string Kind = TaskKinds.MissingUtilityReading;
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly Guid OrganizationId = Guid.NewGuid();

    private readonly Mock<ITaskProvider> _provider = new();
    private readonly Mock<ITaskRepository> _repository = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly CurrentUserAccessor _currentUserAccessor = new();
    private readonly List<TaskItem> _added = [];
    private readonly TaskSynchronizer _synchronizer;

    public TaskSynchronizerTests()
    {
        _provider.Setup(p => p.Kind).Returns(Kind);
        _unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<(int, int)>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<(int, int)>> operation, CancellationToken ct) => operation(ct));
        _repository
            .Setup(r => r.AddAsync(It.IsAny<TaskItem>(), It.IsAny<CancellationToken>()))
            .Callback((TaskItem task, CancellationToken _) => _added.Add(task))
            .Returns(Task.CompletedTask);

        _synchronizer = new TaskSynchronizer(
            [_provider.Object], _repository.Object, _unitOfWork.Object, _currentUserAccessor,
            NullLogger<TaskSynchronizer>.Instance);
    }

    private static TaskSystemDetails Details(string key, string title = "Record the readings") =>
        new(Kind, key, Guid.NewGuid(), Guid.NewGuid(), title, TaskPriority.Normal, Today, TaskEntityTypes.Room,
            Guid.NewGuid(), new Dictionary<string, string>());

    private void SetupOpen(params TaskSystemDetails[] details) =>
        _provider
            .Setup(p => p.ListOpenAsync(OrganizationId, Today, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(details);

    private void SetupExisting(params TaskItem[] tasks) =>
        _repository
            .Setup(r => r.ListOpenSystemForUpdateAsync(OrganizationId, Kind, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(tasks.ToList());

    [Fact]
    public async Task SyncAsync_CreatesRefreshesAndResolves()
    {
        var kept = TaskItem.CreateSystem(OrganizationId, Details("kept"), DateTimeOffset.UtcNow);
        var gone = TaskItem.CreateSystem(OrganizationId, Details("gone"), DateTimeOffset.UtcNow);
        SetupExisting(kept, gone);
        SetupOpen(Details("kept", "New title"), Details("new"), Details("new"));

        var result = await _synchronizer.SyncAsync(OrganizationId, kind: null, Today);

        Assert.Equal(new TaskSyncResult(1, 1, 0), result);
        Assert.Equal("new", Assert.Single(_added).SourceKey);
        Assert.Equal(("New title", TaskItemStatus.Open), (kept.Title, kept.Status));
        Assert.Equal(TaskItemStatus.Resolved, gone.Status);
        _unitOfWork.Verify(u => u.DiscardChanges(), Times.Once);
    }

    [Fact]
    public async Task SyncAsync_OtherKind_SkipsTheProvider()
    {
        var result = await _synchronizer.SyncAsync(OrganizationId, TaskKinds.OverdueInvoice, Today);

        Assert.Equal(new TaskSyncResult(0, 0, 0), result);
        _provider.Verify(p => p.ListOpenAsync(
            It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SyncAsync_LostRace_CountsAsFailedWithoutThrowing()
    {
        SetupExisting();
        SetupOpen(Details("new"));
        _unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<(int, int)>>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintViolationException(
                UniqueIndexNames.TaskOrganizationIdSourceKey, new Exception("duplicate")));

        var result = await _synchronizer.SyncAsync(OrganizationId, kind: null, Today);

        Assert.Equal(1, result.FailedKinds);
    }

    [Fact]
    public async Task TrySyncAsync_RunsAsSystemActor_AndRestoresTheFlag()
    {
        var sawSystemActor = false;
        SetupExisting();
        _provider
            .Setup(p => p.ListOpenAsync(OrganizationId, It.IsAny<DateOnly>(), null, It.IsAny<CancellationToken>()))
            .Callback(() => sawSystemActor = _currentUserAccessor.IsSystemActor)
            .ThrowsAsync(new InvalidOperationException("boom"));

        await _synchronizer.TrySyncAsync(OrganizationId, Kind);

        Assert.True(sawSystemActor);
        Assert.False(_currentUserAccessor.IsSystemActor);
    }

    [Fact]
    public async Task TrySyncAsync_RunsWithoutTheCallerToken_AndNeverThrows()
    {
        var token = new CancellationToken(canceled: true);
        SetupExisting();
        _provider
            .Setup(p => p.ListOpenAsync(OrganizationId, It.IsAny<DateOnly>(), null, It.IsAny<CancellationToken>()))
            .Callback((Guid _, DateOnly _, Guid? _, CancellationToken ct) => token = ct)
            .ThrowsAsync(new OperationCanceledException());

        await _synchronizer.TrySyncAsync(OrganizationId, Kind);

        Assert.False(token.CanBeCanceled);
    }

    [Fact]
    public async Task TrySyncRoomAsync_LocksAndAsksForThatRoomOnly()
    {
        var roomId = Guid.NewGuid();
        _repository
            .Setup(r => r.ListOpenSystemForUpdateAsync(OrganizationId, Kind, roomId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _provider
            .Setup(p => p.ListOpenAsync(OrganizationId, It.IsAny<DateOnly>(), roomId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Details("room")]);

        await _synchronizer.TrySyncRoomAsync(OrganizationId, roomId);

        Assert.Equal("room", Assert.Single(_added).SourceKey);
        _repository.Verify(r => r.ListOpenSystemForUpdateAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), null, It.IsAny<CancellationToken>()), Times.Never);
    }
}
