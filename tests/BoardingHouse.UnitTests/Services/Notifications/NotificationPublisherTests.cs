using Moq;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services.Notifications;

public class NotificationPublisherTests
{
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly NotificationMessage Message =
        new(NotificationAudience.Tenant, "Title", "Content", NotificationEntityTypes.Invoice, Guid.NewGuid());

    private readonly Mock<INotificationRepository> _notificationRepository = new();
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<INotificationChannelSender> _emailSender = new();
    private readonly Mock<INotificationSignal> _signal = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly List<Func<Task>> _afterCommit = [];
    private readonly List<Notification> _staged = [];
    private readonly NotificationPublisher _publisher;

    public NotificationPublisherTests()
    {
        _emailSender.SetupGet(s => s.Channel).Returns(NotificationChannel.Email);
        _emailSender.Setup(s => s.CanReach(It.IsAny<User>())).Returns((User user) => user.CanReceiveEmail);
        _notificationRepository
            .Setup(r => r.AddAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()))
            .Callback((Notification notification, CancellationToken _) => _staged.Add(notification));

        _unitOfWork.Setup(u => u.AfterCommit(It.IsAny<Func<Task>>())).Callback((Func<Task> action) => _afterCommit.Add(action));

        _publisher = new NotificationPublisher(
            _notificationRepository.Object,
            _userRepository.Object,
            [_emailSender.Object],
            _signal.Object,
            _unitOfWork.Object);
    }

    private Task PublishAsync(User user, params NotificationChannel[] channels)
    {
        _userRepository
            .Setup(r => r.ListByIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([user]);
        return _publisher.PublishAsync([user.Id], Message, channels, OrganizationId);
    }

    private static User NewUser(string? email, bool isActive = true, bool verificationRequired = false) =>
        TestEntities.New<User>(new
        {
            FullName = "Tenant",
            Email = email,
            Phone = "0900000000",
            PasswordHash = "hash",
            IsActive = isActive,
            EmailVerificationRequired = verificationRequired,
            CreatedBy = SentinelActors.System
        });

    [Fact]
    public async Task PublishAsync_StagesOneRowPerChannel()
    {
        var user = NewUser("tenant@example.com");

        await PublishAsync(user, NotificationChannel.InApp, NotificationChannel.Email);

        Assert.Equal([NotificationChannel.InApp, NotificationChannel.Email], _staged.Select(n => n.Channel));
        Assert.All(_staged, n => Assert.Equal(
            (user.Id, (Guid?)OrganizationId, "Title", Message.EntityId), (n.UserId, n.OrganizationId, n.Title, n.EntityId)));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("tenant@example.com", true)]
    public async Task PublishAsync_NoUsableEmail_StagesTheInAppRowOnly(string? email, bool verificationRequired)
    {
        await PublishAsync(
            NewUser(email, verificationRequired: verificationRequired), NotificationChannel.InApp, NotificationChannel.Email);

        Assert.Equal(NotificationChannel.InApp, Assert.Single(_staged).Channel);
    }

    [Fact]
    public async Task PublishAsync_InactiveUser_StagesNothing()
    {
        await PublishAsync(NewUser("tenant@example.com", isActive: false), NotificationChannel.InApp);

        Assert.Empty(_staged);
    }

    [Fact]
    public async Task PublishAsync_ChannelWithoutASender_IsAProgrammingError() =>
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => PublishAsync(NewUser("tenant@example.com"), NotificationChannel.Sms));

    [Fact]
    public async Task PublishAsync_InApp_SignalsTheUserAfterTheCommitOnly()
    {
        var user = NewUser("tenant@example.com");

        await PublishAsync(user, NotificationChannel.InApp, NotificationChannel.Email);

        _signal.VerifyNoOtherCalls();
        await Assert.Single(_afterCommit)();
        _signal.Verify(s => s.NotificationsChangedAsync(new[] { user.Id }), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_EmailOnly_SignalsNobody()
    {
        await PublishAsync(NewUser("tenant@example.com"), NotificationChannel.Email);

        Assert.Empty(_afterCommit);
    }
}
