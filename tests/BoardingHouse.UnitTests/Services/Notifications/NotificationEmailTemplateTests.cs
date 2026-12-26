using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.UnitTests.Services.Notifications;

public class NotificationEmailTemplateTests
{
    private static Notification Create(string title, string? content) => Notification.Create(
        Guid.NewGuid(),
        NotificationChannel.Email,
        new NotificationMessage(NotificationAudience.Tenant, title, content),
        organizationId: null,
        DateTimeOffset.UtcNow);

    [Fact]
    public void Build_EncodesWhatPeopleTypedAndKeepsLineBreaks()
    {
        var email = NotificationEmailTemplate.Build("tenant@example.com", Create("Room <A>", "Line 1\n<b>Line 2</b>"));

        Assert.Equal(("tenant@example.com", "Room <A>"), (email.To, email.Subject));
        Assert.Contains("Room &lt;A&gt;</h2>", email.HtmlBody);
        Assert.Contains("<p>Line 1<br>&lt;b&gt;Line 2&lt;/b&gt;</p>", email.HtmlBody);
    }

    [Fact]
    public void Build_TitleOnly_HasNoEmptyParagraph() =>
        Assert.DoesNotContain("<p></p>", NotificationEmailTemplate.Build("tenant@example.com", Create("Title", null)).HtmlBody);
}
