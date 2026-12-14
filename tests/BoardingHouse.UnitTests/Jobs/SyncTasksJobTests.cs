using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Api.Common.CurrentUser;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;

namespace BoardingHouse.UnitTests.Jobs;

public class SyncTasksJobTests
{
    [Fact]
    public async Task RunAsync_SyncsEveryOrganizationAsSystemActor()
    {
        var today = new DateOnly(2026, 12, 10);
        var organizationIds = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() };
        var organizationRepository = new Mock<IOrganizationRepository>();
        organizationRepository.Setup(r => r.ListIdsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(organizationIds);
        var synchronizer = new Mock<ITaskSynchronizer>();
        synchronizer
            .Setup(s => s.SyncAsync(It.IsAny<Guid>(), null, today, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TaskSyncResult(1, 0, 0));
        var currentUserAccessor = new CurrentUserAccessor();

        await new SyncTasksJob(
                organizationRepository.Object, synchronizer.Object, currentUserAccessor, NullLogger<SyncTasksJob>.Instance)
            .RunAsync(today);

        Assert.True(currentUserAccessor.IsSystemActor);
        foreach (var organizationId in organizationIds)
        {
            synchronizer.Verify(s => s.SyncAsync(organizationId, null, today, It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
