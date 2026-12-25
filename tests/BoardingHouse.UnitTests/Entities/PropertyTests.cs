using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.UnitTests.Entities;

public class PropertyTests
{
    [Fact]
    public void Update_BlankName_ThrowsAndKeepsTheName()
    {
        var details = new PropertyDetails(
            "Sunrise House", null, null, null, null, null, IsActive: true, DefaultBillingDay: null, LateFeePolicy.None);
        var property = Property.Create(Guid.NewGuid(), details, SentinelActors.System);

        var ex = Assert.Throws<DomainException>(() => property.Update(details with { Name = " " }));

        Assert.Equal(("Name is required", "Sunrise House"), (ex.Message, property.Name));
    }
}
