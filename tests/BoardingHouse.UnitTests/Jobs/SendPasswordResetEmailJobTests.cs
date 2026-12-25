using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using BoardingHouse.Api.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Application.Services.PasswordReset;
using BoardingHouse.Domain.Identity;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Jobs;

public class SendPasswordResetEmailJobTests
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
            .Setup(u => u.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<string?>>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintViolationException(
                UniqueIndexNames.PasswordResetTokenUserId, new Exception("duplicate key")));
        var messageDispatcher = new Mock<IMessageDispatcher>();
        var job = new SendPasswordResetEmailJob(
            userRepository.Object,
            Mock.Of<IPasswordResetTokenRepository>(),
            unitOfWork.Object,
            messageDispatcher.Object,
            new CurrentUserAccessor(),
            Options.Create(new PasswordResetOptions()),
            NullLogger<SendPasswordResetEmailJob>.Instance);

        await job.RunAsync(email);

        unitOfWork.VerifyAll();
        messageDispatcher.VerifyNoOtherCalls();
    }
}
