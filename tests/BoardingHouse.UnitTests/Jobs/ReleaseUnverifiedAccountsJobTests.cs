using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using BoardingHouse.Api.Common.CurrentUser;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.EmailVerification;

namespace BoardingHouse.UnitTests.Jobs;

public class ReleaseUnverifiedAccountsJobTests
{
    [Fact]
    public async Task RunAsync_OneAccountFails_StillReleasesTheOthersAndDiscardsChangesEachTime()
    {
        var failing = Guid.NewGuid();
        var releasable = Guid.NewGuid();
        var userRepository = new Mock<IUserRepository>();
        userRepository
            .Setup(r => r.ListReleasableUnverifiedIdsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([failing, releasable]);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .SetupSequence(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"))
            .ReturnsAsync(true);
        var userCache = new Mock<IUserCache>();
        var job = new ReleaseUnverifiedAccountsJob(
            userRepository.Object,
            Mock.Of<IEmailVerificationTokenRepository>(),
            unitOfWork.Object,
            userCache.Object,
            new CurrentUserAccessor(),
            Options.Create(new EmailVerificationOptions()),
            NullLogger<ReleaseUnverifiedAccountsJob>.Instance);

        await job.RunAsync();

        userCache.Verify(c => c.InvalidateAsync(releasable, It.IsAny<CancellationToken>()), Times.Once);
        userCache.VerifyNoOtherCalls();
        unitOfWork.Verify(u => u.DiscardChanges(), Times.Exactly(2));
    }
}
