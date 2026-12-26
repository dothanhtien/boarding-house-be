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
    public void Create_TitleCutInsideAnEmoji_DropsTheWholeEmoji()
    {
        var start = new string('a', Notification.TitleMaxLength - 2);

        Assert.Equal(start + "…", Create(title: start + "😀 and more").Title);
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

    [Fact]
    public void Claim_CountsTheAttemptAndHidesTheRowFromOtherRuns()
    {
        var notification = Create();

        notification.Claim(Now);

        Assert.Equal((1, (DateTimeOffset?)(Now + Notification.ClaimDuration)), (notification.AttemptCount, notification.NextAttemptAt));
    }

    [Fact]
    public void MarkSent_ClosesTheNotification()
    {
        var notification = Create();
        notification.Claim(Now);

        notification.MarkSent(Now.AddSeconds(2));

        Assert.Equal(
            (NotificationDeliveryStatus.Delivered, (DateTimeOffset?)Now.AddSeconds(2), (DateTimeOffset?)null),
            (notification.DeliveryStatus, notification.SentAt, notification.NextAttemptAt));
        Assert.Throws<InvalidOperationException>(() => notification.Claim(Now));
    }

    [Fact]
    public void MarkFailed_WaitsLongerEachTimeThenGivesUp()
    {
        var notification = Create();
        var delays = new List<TimeSpan>();

        for (var attempt = 1; attempt < Notification.MaxAttempts; attempt++)
        {
            notification.Claim(Now);
            notification.MarkFailed("Connection refused", Now);
            Assert.Equal(NotificationDeliveryStatus.Pending, notification.DeliveryStatus);
            delays.Add(notification.NextAttemptAt!.Value - Now);
        }

        notification.Claim(Now);
        notification.MarkFailed("Mailbox unavailable", Now);

        Assert.Equal(
            [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)], delays);
        Assert.Equal(
            (NotificationDeliveryStatus.Failed, "Mailbox unavailable", (DateTimeOffset?)null, Notification.MaxAttempts),
            (notification.DeliveryStatus, notification.LastError, notification.NextAttemptAt, notification.AttemptCount));
    }

    [Fact]
    public void Postpone_DoesNotCountTheAttempt()
    {
        var notification = Create();
        notification.Claim(Now);

        notification.Postpone("Daily limit exceeded", Now.AddDays(1));

        Assert.Equal(
            (NotificationDeliveryStatus.Pending, 0, (DateTimeOffset?)Now.AddDays(1), "Daily limit exceeded"),
            (notification.DeliveryStatus, notification.AttemptCount, notification.NextAttemptAt, notification.LastError));
    }
}
