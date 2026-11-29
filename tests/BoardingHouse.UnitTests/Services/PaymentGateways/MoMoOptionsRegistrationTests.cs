using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using BoardingHouse.Infrastructure;
using BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;

namespace BoardingHouse.UnitTests.Services.PaymentGateways;

// The rules AddInfrastructure attaches to MoMoOptions; ValidateOnStart runs the same ones when the API starts
public class MoMoOptionsRegistrationTests
{
    private static MoMoOptions Resolve(Dictionary<string, string?> momo)
    {
        var settings = new Dictionary<string, string?>
        {
            ["MoMo:BaseUrl"] = "https://test-payment.momo.vn",
            ["MoMo:RedirectUrl"] = "https://app.test/payments/momo-return",
            ["MoMo:IpnUrl"] = "https://api.test/api/payment-gateways/momo/ipn"
        };
        foreach (var (key, value) in momo)
        {
            settings[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MoMoOptions>>().Value;
    }

    [Fact]
    public void RequestTypeNotConfigured_DefaultsToWalletAndCards() =>
        Assert.Equal("payWithMethod", Resolve([]).RequestType);

    [Theory]
    [InlineData("captureWallet")]
    [InlineData("payWithATM")]
    [InlineData("payWithCC")]
    public void KnownRequestType_IsBound(string requestType) =>
        Assert.Equal(requestType, Resolve(new() { ["MoMo:RequestType"] = requestType }).RequestType);

    [Theory]
    [InlineData("payWithCard")]
    [InlineData("capturewallet")]
    public void UnknownRequestType_IsRejected(string requestType)
    {
        var ex = Assert.Throws<OptionsValidationException>(
            () => Resolve(new() { ["MoMo:RequestType"] = requestType }));

        Assert.Contains(MoMoOptions.UnknownRequestTypeMessage, ex.Failures);
    }

    [Fact]
    public void HttpBaseUrl_IsRejected()
    {
        var ex = Assert.Throws<OptionsValidationException>(
            () => Resolve(new() { ["MoMo:BaseUrl"] = "http://test-payment.momo.vn" }));

        Assert.Contains(MoMoOptions.BaseUrlMustBeHttpsMessage, ex.Failures);
    }
}
