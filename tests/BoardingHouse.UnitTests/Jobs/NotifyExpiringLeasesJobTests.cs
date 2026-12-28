using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Jobs;

public class NotifyExpiringLeasesJobTests
{
    [Fact]
    public async Task RunAsync_LeaseRenewedAfterItWasListed_NotifiesNobody()
    {
        var today = new DateOnly(2026, 12, 27);
        var lease = TestEntities.New<Lease>(new { Status = LeaseStatus.Active, EndDate = today.AddDays(20) });

        var noticeRepository = new Mock<ILeaseExpiryNoticeRepository>();
        noticeRepository
            .Setup(r => r.ListLeaseIdsToNotifyAsync(today, It.IsAny<CancellationToken>()))
            .ReturnsAsync([lease.Id]);

        var leaseRepository = new Mock<ILeaseRepository>();
        leaseRepository
            .Setup(r => r.GetAggregateForUpdateAsync(lease.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(lease);
        leaseRepository
            .Setup(r => r.ExistsByPreviousLeaseIdAsync(lease.Id, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var recipientQueries = new Mock<INotificationRecipientQueries>();
        recipientQueries
            .Setup(q => q.GetRoomOfLeaseAsync(lease.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NotificationRoom("101", "Hoa Mai House"));
        recipientQueries
            .Setup(q => q.ListOrganizationAdminIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([Guid.NewGuid()]);
        recipientQueries
            .Setup(q => q.ListRepresentativeIdsAsync(lease.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Guid.NewGuid()]);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<bool>> operation, CancellationToken ct) => operation(ct));

        var publisher = new Mock<INotificationPublisher>();

        await new NotifyExpiringLeasesJob(
            noticeRepository.Object,
            leaseRepository.Object,
            recipientQueries.Object,
            publisher.Object,
            unitOfWork.Object,
            Mock.Of<ICurrentUserAccessor>(),
            NullLogger<NotifyExpiringLeasesJob>.Instance).RunAsync(today);

        publisher.VerifyNoOtherCalls();
        noticeRepository.Verify(
            r => r.AddAsync(It.IsAny<LeaseExpiryNotice>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
