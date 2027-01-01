using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tasks;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Api.Common.CurrentUser;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services;

public class TaskServiceTests
{
    private readonly Mock<ITaskQueries> _queries = new();
    private readonly Mock<IOrganizationScopeAccessor> _scopeAccessor = new();
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly TaskService _service;

    public TaskServiceTests()
    {
        var allowed = new OrganizationScope { IsUnrestricted = false, OrganizationIds = new HashSet<Guid> { _organizationId } };
        _scopeAccessor
            .Setup(a => a.GetScopeAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(allowed);
        // This caller cannot read invoices
        _scopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.Invoice, PermissionActions.Read, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OrganizationScope.None);

        var currentUser = new CurrentUserAccessor
        {
            User = TestEntities.New<User>(new { FullName = "Staff", PasswordHash = "hash", CreatedBy = Guid.NewGuid() })
        };

        _service = new TaskService(
            _queries.Object, new Mock<ITaskRepository>().Object, new Mock<IOrganizationRepository>().Object,
            new Mock<IPropertyRepository>().Object, new Mock<IRoomRepository>().Object, _scopeAccessor.Object,
            new Mock<ICurrentOrganizationAccessor>().Object, currentUser, new Mock<IUnitOfWork>().Object,
            NullLogger<TaskService>.Instance);
    }

    [Fact]
    public async Task SearchAsync_LeavesOutKindsWhoseSourceTheCallerCannotRead()
    {
        IReadOnlyCollection<string>? kinds = null;
        _queries
            .Setup(q => q.SearchAsync(_organizationId, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<TaskListQuery>(),
                It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, IReadOnlyCollection<string> k, TaskListQuery _, Guid _, DateOnly _, CancellationToken _) => kinds = k)
            .ReturnsAsync(new PagedResult<TaskResponse> { Items = [], Page = 1, PageSize = 20, TotalItems = 0 });

        await _service.SearchAsync(new TaskListQuery { OrganizationId = _organizationId });

        Assert.Equal(
            [TaskKinds.Manual, TaskKinds.MissingUtilityReading, TaskKinds.ExpiringLease, TaskKinds.UnactivatedLease],
            kinds!.ToArray());
    }

    private TaskDetailResponse Detail(Guid id, string kind) => new()
    {
        Id = id, OrganizationId = _organizationId, Kind = kind,
        Source = kind == TaskKinds.Manual ? TaskSource.Manual : TaskSource.System,
        Title = "Collect", Description = null, Status = TaskItemStatus.Open, Priority = TaskPriority.High,
        DueDate = null, IsOverdue = false, SnoozedUntil = null, PropertyId = null, PropertyName = null, RoomId = null,
        RoomNumber = null, Assignee = null, EntityType = null, EntityId = null,
        Metadata = new Dictionary<string, string>(), CreatedAt = DateTimeOffset.UtcNow, ClosedAt = null,
        StatusHistories = []
    };

    [Fact]
    public async Task GetAsync_HiddenKind_ThrowsNotFound()
    {
        var id = Guid.NewGuid();
        _queries
            .Setup(q => q.GetAsync(id, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Detail(id, TaskKinds.OverdueInvoice));

        await Assert.ThrowsAsync<AppNotFoundException>(() => _service.GetAsync(id));
    }

    [Fact]
    public async Task CreateAsync_CallerWithoutTaskRead_StillGetsTheSavedTask()
    {
        _scopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.Task, PermissionActions.Read, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OrganizationScope.None);
        _queries
            .Setup(q => q.GetAsync(It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, DateOnly _, CancellationToken _) => Detail(id, TaskKinds.Manual));

        var task = await _service.CreateAsync(new CreateTaskRequest { OrganizationId = _organizationId, Title = "Fix the door" });

        Assert.Equal(TaskKinds.Manual, task.Kind);
    }

    [Fact]
    public async Task SearchAsync_NoOrganization_ThrowsValidation()
    {
        await Assert.ThrowsAsync<AppValidationException>(() => _service.SearchAsync(new TaskListQuery()));
    }
}
