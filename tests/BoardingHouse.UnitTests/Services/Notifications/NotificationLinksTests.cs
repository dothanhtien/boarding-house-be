using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.UnitTests.Services.Notifications;

public class NotificationLinksTests
{
    private static readonly Guid EntityId = Guid.NewGuid();

    [Theory]
    [InlineData(NotificationAudience.Tenant, NotificationEntityTypes.Invoice, "tenant-portal/invoices")]
    [InlineData(NotificationAudience.Tenant, NotificationEntityTypes.Lease, "tenant-portal/leases")]
    [InlineData(NotificationAudience.Manage, NotificationEntityTypes.Lease, "leases")]
    public void Build_OpensThePageOfTheAudience(NotificationAudience audience, string entityType, string path)
    {
        foreach (var baseUrl in new[] { "https://app.test", "https://app.test/" })
        {
            Assert.Equal($"https://app.test/{path}/{EntityId}", NotificationLinks.Build(baseUrl, Create(audience, entityType)));
        }
    }

    [Theory]
    [InlineData(NotificationAudience.Manage, NotificationEntityTypes.Task)]
    [InlineData(NotificationAudience.Tenant, null)]
    public void Build_NoPageOfItsOwn_ReturnsNull(NotificationAudience audience, string? entityType) =>
        Assert.Null(NotificationLinks.Build("https://app.test", Create(audience, entityType)));

    private static Notification Create(NotificationAudience audience, string? entityType) => Notification.Create(
        Guid.NewGuid(),
        NotificationChannel.Email,
        new NotificationMessage(audience, "Title", EntityType: entityType, EntityId: entityType is null ? null : EntityId),
        organizationId: null,
        DateTimeOffset.UtcNow);
}
