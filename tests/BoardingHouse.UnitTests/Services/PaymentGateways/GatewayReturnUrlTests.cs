using BoardingHouse.Infrastructure.Services.PaymentGateways;

namespace BoardingHouse.UnitTests.Services.PaymentGateways;

public class GatewayReturnUrlTests
{
    private static readonly Guid InvoiceId = Guid.Parse("3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f");

    [Theory]
    [InlineData("https://app.test/return", "https://app.test/return?invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f")]
    [InlineData("https://app.test/return?lang=vi", "https://app.test/return?lang=vi&invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f")]
    [InlineData("https://app.test/return?", "https://app.test/return?invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f")]
    [InlineData("https://app.test/return?lang=vi&", "https://app.test/return?lang=vi&invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f")]
    [InlineData("https://app.test/return#top", "https://app.test/return?invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f#top")]
    [InlineData("https://app.test/return?lang=vi#/a?b=1", "https://app.test/return?lang=vi&invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f#/a?b=1")]
    [InlineData("https://app.test/return#", "https://app.test/return?invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f#")]
    public void For_AddsTheInvoiceIdAsAQueryParameter(string returnUrl, string expected) =>
        Assert.Equal(expected, GatewayReturnUrl.For(returnUrl, InvoiceId));

    [Fact]
    public void For_WritesTheInvoiceIdWithDashes() =>
        Assert.EndsWith(
            "invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f",
            GatewayReturnUrl.For("https://app.test/return", InvoiceId));

    [Fact]
    public void InvoiceIdParameter_IsWhatTheFrontendReads() =>
        Assert.Equal("invoiceId", GatewayReturnUrl.InvoiceIdParameter);
}
