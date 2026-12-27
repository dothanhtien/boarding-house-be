using BoardingHouse.Application.DTOs.Invoices;

namespace BoardingHouse.UnitTests.DTOs;

public class SendInvoicesRequestValidatorTests
{
    private readonly SendInvoicesRequestValidator _validator = new();

    [Fact]
    public void FirstDayOfAMonth_IsValid() =>
        Assert.True(_validator.Validate(new SendInvoicesRequest { BillingMonth = new DateOnly(2026, 12, 1) }).IsValid);

    [Fact]
    public void Missing_IsRequired() =>
        Assert.Equal("BillingMonth is required", Assert.Single(_validator.Validate(new SendInvoicesRequest()).Errors).ErrorMessage);

    [Fact]
    public void AnotherDay_IsRejected() =>
        Assert.Equal(
            "BillingMonth must be the first day of a month",
            Assert.Single(_validator.Validate(new SendInvoicesRequest { BillingMonth = new DateOnly(2026, 12, 2) }).Errors).ErrorMessage);
}
