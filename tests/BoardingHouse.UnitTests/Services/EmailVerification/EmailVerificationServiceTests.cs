using System.Linq.Expressions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.BackgroundJobs;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Infrastructure.Services.Throttling;

namespace BoardingHouse.UnitTests.Services.EmailVerification;

public class EmailVerificationServiceTests
{
    private static readonly VerificationEmail Email =
        new(Guid.NewGuid(), "user@test.com", "raw-token", MessageKind.EmailConfirmation);

    private readonly Mock<IBackgroundJobQueue> _jobs = new();
    private readonly EmailVerificationService _sut;

    public EmailVerificationServiceTests()
    {
        var options = Options.Create(new EmailVerificationOptions());
        _sut = new EmailVerificationService(
            Mock.Of<IUserRepository>(),
            Mock.Of<IEmailVerificationTokenRepository>(),
            Mock.Of<IUnitOfWork>(),
            Mock.Of<IMessageDispatcher>(),
            _jobs.Object,
            new EmailVerificationThrottle(
                new DistributedAttemptLimiter(
                    new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
                    NullLogger<DistributedAttemptLimiter>.Instance),
                options),
            options,
            NullLogger<EmailVerificationService>.Instance);
    }

    [Fact]
    public void Queue_EnqueuesTheJobWithTheAddressOnly()
    {
        Expression<Func<SendVerificationEmailJob, Task>>? queued = null;
        _jobs.Setup(j => j.Enqueue(It.IsAny<Expression<Func<SendVerificationEmailJob, Task>>>()))
            .Callback((Expression<Func<SendVerificationEmailJob, Task>> job) => queued = job);

        _sut.Queue(Email);

        var call = Assert.IsAssignableFrom<MethodCallExpression>(queued!.Body);
        Assert.Equal(nameof(SendVerificationEmailJob.RunAsync), call.Method.Name);
        Assert.Equal("user@test.com", Expression.Lambda(call.Arguments[0]).Compile().DynamicInvoke());
    }

    [Fact]
    public void Queue_EnqueueFails_DoesNotThrow()
    {
        _jobs.Setup(j => j.Enqueue(It.IsAny<Expression<Func<SendVerificationEmailJob, Task>>>()))
            .Throws(new InvalidOperationException("job storage unavailable"));

        var ex = Record.Exception(() => _sut.Queue(Email));

        Assert.Null(ex);
    }
}
