using BoardingHouse.Domain.Common;
using BoardingHouse.Application.Common;

namespace BoardingHouse.UnitTests.Common;

public class EmailAddressTests
{
    [Theory]
    [InlineData(" User@Test.COM ", "user@test.com")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalize_TrimsAndLowercases(string? input, string? expected)
    {
        Assert.Equal(expected, EmailAddress.Normalize(input));
    }

    [Theory]
    [InlineData("nguyenvana@gmail.com", "ng***@gmail.com")]
    [InlineData("ab@test.com", "a***@test.com")]
    [InlineData("a@test.com", "a***@test.com")]
    public void Mask_KeepsDomainAndFixedLengthPrefix(string input, string expected)
    {
        Assert.Equal(expected, EmailAddress.Mask(input));
    }

    [Fact]
    public void Create_NormalizesTheValue()
    {
        Assert.Equal("user@test.com", EmailAddress.Create(" User@Test.COM ").Value);
    }

    [Theory]
    [InlineData(" ", "Email is required")]
    [InlineData("user.test.com", "Email is invalid")]
    [InlineData("@test.com", "Email is invalid")]
    [InlineData("user@", "Email is invalid")]
    [InlineData("a@b@test.com", "Email is invalid")]
    public void Create_InvalidEmail_Throws(string input, string message)
    {
        Assert.Equal(message, Assert.Throws<DomainException>(() => EmailAddress.Create(input)).Message);
    }

    [Fact]
    public void Create_TooLong_Throws()
    {
        var email = new string('a', EmailAddress.MaxLength) + "@test.com";

        Assert.Throws<DomainException>(() => EmailAddress.Create(email));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void CreateOptional_Blank_ReturnsNull(string? input)
    {
        Assert.Null(EmailAddress.CreateOptional(input));
    }

    [Fact]
    public void Create_SameAddressInAnotherCase_IsEqual()
    {
        Assert.Equal(EmailAddress.Create("User@Test.com"), EmailAddress.Create("user@test.COM"));
    }
}
