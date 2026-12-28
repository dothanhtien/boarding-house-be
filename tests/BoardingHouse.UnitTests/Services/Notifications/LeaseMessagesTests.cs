using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services.Notifications;

public class LeaseMessagesTests
{
    private static readonly NotificationRoom Room = new("101", "Hoa Mai House");
    private static readonly DateOnly EndDate = new(2027, 1, 31);
    private static readonly Lease Lease = TestEntities.New<Lease>(new { LeaseCode = "HD-0001" });

    [Fact]
    public void ExpiringForManagers()
    {
        var message = LeaseMessages.ExpiringForManagers(Lease, EndDate, Room, EndDate.AddDays(-30));

        Assert.Equal("Lease of room 101 ends on 31/01/2027", message.Title);
        Assert.Equal(
            "Lease HD-0001 (Hoa Mai House) ends on 31/01/2027 (30 days left). Renew it or plan the move-out.",
            message.Content);
        Assert.Equal(
            (NotificationAudience.Manage, NotificationEntityTypes.Lease, (Guid?)Lease.Id),
            (message.Audience, message.EntityType, message.EntityId));
    }

    [Fact]
    public void ExpiringForTenant_OnTheLastDay()
    {
        var message = LeaseMessages.ExpiringForTenant(Lease, EndDate, Room, EndDate);

        Assert.Equal(NotificationAudience.Tenant, message.Audience);
        Assert.Contains("(today). Contact your landlord", message.Content);
    }
}
