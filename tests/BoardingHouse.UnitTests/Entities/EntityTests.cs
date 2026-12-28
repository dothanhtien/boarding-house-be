using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Entities;

public class EntityTests
{
    [Fact]
    public void Equals_SameTypeAndId_IsEqual()
    {
        var id = Guid.NewGuid();
        var first = TestEntities.New<User>(new { Id = id, FullName = "A" });
        var second = TestEntities.New<User>(new { Id = id, FullName = "B" });

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void Equals_DifferentIdOrType_IsNotEqual()
    {
        var id = Guid.NewGuid();

        Assert.NotEqual(TestEntities.New<User>(new { Id = id }), TestEntities.New<User>(new { Id = Guid.NewGuid() }));
        Assert.NotEqual<Entity>(TestEntities.New<User>(new { Id = id }), TestEntities.New<Role>(new { Id = id }));
    }
}
