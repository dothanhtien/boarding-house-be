using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.BackgroundJobs;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.UnitTests.Services;

// Only the races a request cannot reproduce on demand; the rest is in LeasesControllerIntegrationTests
public class LeaseServiceTests
{
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly LeaseService _service;

    public LeaseServiceTests()
    {
        _service = new LeaseService(
            Mock.Of<IUserRepository>(),
            Mock.Of<IRoomRepository>(),
            Mock.Of<ILeaseRepository>(),
            Mock.Of<ILeaseQueries>(),
            Mock.Of<IUtilityServiceRepository>(),
            Mock.Of<IDepositReturnRepository>(),
            Mock.Of<IInvoiceRepository>(),
            _unitOfWork.Object,
            Mock.Of<IOrganizationScopeAccessor>(),
            Mock.Of<ICurrentUserAccessor>(),
            Mock.Of<ICurrentOrganizationAccessor>(),
            Mock.Of<ITaskSynchronizer>(),
            Mock.Of<IBackgroundJobQueue>(),
            NullLogger<LeaseService>.Instance);
    }

    private void SetupCommitViolates(string constraintName) =>
        _unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<Lease>>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintViolationException(constraintName, new Exception("duplicate key")));

    private static CreateLeaseRequest CreateRequest() => new() { RoomId = Guid.NewGuid(), StartDate = new DateOnly(2026, 11, 1) };

    [Fact]
    public async Task CreateAsync_GeneratedCodeCollides_AsksToRetry()
    {
        SetupCommitViolates(UniqueIndexNames.LeaseOrganizationIdLeaseCode);

        var ex = await Assert.ThrowsAsync<AppConflictException>(() => _service.CreateAsync(CreateRequest()));

        Assert.Contains("please retry", ex.Message);
    }

    [Fact]
    public async Task CreateAsync_PreviousLeaseRenewedConcurrently_ThrowsAlreadyRenewed()
    {
        SetupCommitViolates(UniqueIndexNames.LeasePreviousLeaseId);

        var ex = await Assert.ThrowsAsync<AppConflictException>(() => _service.CreateAsync(CreateRequest()));

        Assert.Equal(Lease.AlreadyRenewedMessage, ex.Message);
    }

    [Fact]
    public async Task UpdateAsync_PreviousLeaseRenewedConcurrently_ThrowsAlreadyRenewed()
    {
        SetupCommitViolates(UniqueIndexNames.LeasePreviousLeaseId);

        var ex = await Assert.ThrowsAsync<AppConflictException>(() =>
            _service.UpdateAsync(Guid.NewGuid(), new UpdateLeaseRequest { PreviousLeaseId = Guid.NewGuid() }));

        Assert.Equal(Lease.AlreadyRenewedMessage, ex.Message);
    }
}
