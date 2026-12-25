using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Api.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Domain.Identity;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Jobs;

public class SendVerificationEmailJobTests
{
    // The link of the other request is the valid one: a second mail would carry a dead link
    [Fact]
    public async Task RunAsync_LinkIssuedConcurrently_SendsNothing()
    {
        const string email = "user@test.com";
        var userRepository = new Mock<IUserRepository>();
        userRepository
            .Setup(r => r.GetByEmailAsync(email, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestEntities.New<User>(new { Email = email, FullName = "User" }));
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<VerificationEmail?>>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintViolationException(
                UniqueIndexNames.EmailVerificationTokenUserId, new Exception("duplicate key")));
        var emailVerificationService = new Mock<IEmailVerificationService>();
        var job = new SendVerificationEmailJob(
            userRepository.Object,
            Mock.Of<IEmailVerificationTokenRepository>(),
            emailVerificationService.Object,
            unitOfWork.Object,
            new CurrentUserAccessor(),
            NullLogger<SendVerificationEmailJob>.Instance);

        await job.RunAsync(email);

        unitOfWork.VerifyAll();
        emailVerificationService.VerifyNoOtherCalls();
    }
}
