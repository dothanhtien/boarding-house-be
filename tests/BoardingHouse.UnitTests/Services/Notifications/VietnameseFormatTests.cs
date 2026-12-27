using System.Globalization;
using BoardingHouse.Application.Services.Notifications;

namespace BoardingHouse.UnitTests.Services.Notifications;

public class VietnameseFormatTests
{
    public static TheoryData<decimal, string> Amounts => new()
    {
        { 0m, "0 VND" },
        { 500m, "500 VND" },
        { 1_234_000.00m, "1.234.000 VND" },
        { 1_234_000.50m, "1.234.000,5 VND" }
    };

    [Theory]
    [MemberData(nameof(Amounts))]
    public void Money_GroupsWithDotsWhateverTheServerCulture(decimal amount, string expected)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        Assert.Equal(expected, VietnameseFormat.Money(amount));
    }

    [Fact]
    public void Date_PutsTheDayFirst() => Assert.Equal("05/01/2027", VietnameseFormat.Date(new DateOnly(2027, 1, 5)));
}
