using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Throttling;
using BoardingHouse.Domain.Identity;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services;

// Only the race a request cannot reproduce on demand; the rest is in TenantProfileControllerIntegrationTests
public class TenantProfileServiceTests
{
    [Fact]
    public async Task UpsertAsync_ProfileCreatedConcurrently_AsksToRetry()
    {
        var userId = Guid.NewGuid();
        var currentUserAccessor = new Mock<ICurrentUserAccessor>();
        currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(TestEntities.New<User>(new { Id = userId, FullName = "Tenant" }));
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintViolationException(UniqueIndexNames.TenantProfileUserId, new Exception("duplicate key")));
        var service = new TenantProfileService(
            Mock.Of<ITenantProfileRepository>(),
            Mock.Of<ITenantQueries>(),
            unitOfWork.Object,
            currentUserAccessor.Object,
            Mock.Of<IAttemptLimiter>(),
            NullLogger<TenantProfileService>.Instance);

        var ex = await Assert.ThrowsAsync<AppConflictException>(() =>
            service.UpsertAsync(userId, new UpdateTenantProfileRequest { PermanentAddress = "1 Main Street" }));

        Assert.Contains("please retry", ex.Message);
    }
}
