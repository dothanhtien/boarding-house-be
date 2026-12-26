using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.UnitTests.Entities;

public class NotificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 3, 0, 0, TimeSpan.Zero);

    private static Notification Create(NotificationChannel channel = NotificationChannel.Email, string title = "Title") =>
        Notification.Create(
            Guid.NewGuid(),
            channel,
            new NotificationMessage(
                NotificationAudience.Tenant, title, "Content", NotificationEntityTypes.Invoice, Guid.NewGuid()),
            Guid.NewGuid(),
            Now);

    [Fact]
    public void Create_InApp_IsDeliveredAtOnce()
    {
        var notification = Create(NotificationChannel.InApp);

        Assert.Equal(
            (NotificationDeliveryStatus.Delivered, (DateTimeOffset?)Now, (DateTimeOffset?)null, false),
            (notification.DeliveryStatus, notification.SentAt, notification.NextAttemptAt, notification.IsRead));
    }

    [Fact]
    public void Create_Email_WaitsForTheNextRun()
    {
        var notification = Create();

        Assert.Equal(
            (NotificationDeliveryStatus.Pending, (DateTimeOffset?)null, (DateTimeOffset?)Now, 0),
            (notification.DeliveryStatus, notification.SentAt, notification.NextAttemptAt, notification.AttemptCount));
    }

    [Fact]
    public void Create_TitleTooLong_IsCut()
    {
        var notification = Create(title: new string('a', Notification.TitleMaxLength + 1));

        Assert.Equal(Notification.TitleMaxLength, notification.Title.Length);
        Assert.EndsWith("…", notification.Title);
    }

    [Fact]
    public void Create_EntityTypeWithoutId_IsAProgrammingError() =>
        Assert.Throws<ArgumentException>(() => Notification.Create(
            Guid.NewGuid(),
            NotificationChannel.InApp,
            new NotificationMessage(NotificationAudience.Manage, "Title", EntityType: NotificationEntityTypes.Task),
            organizationId: null,
            Now));

    [Fact]
    public void MarkRead_Twice_KeepsTheFirstTime()
    {
        var notification = Create(NotificationChannel.InApp);

        notification.MarkRead(Now.AddMinutes(1));
        notification.MarkRead(Now.AddMinutes(2));

        Assert.Equal((true, (DateTimeOffset?)Now.AddMinutes(1)), (notification.IsRead, notification.ReadAt));
    }

    [Fact]
    public void MarkRead_Email_IsAProgrammingError() =>
        Assert.Throws<InvalidOperationException>(() => Create().MarkRead(Now));
}
