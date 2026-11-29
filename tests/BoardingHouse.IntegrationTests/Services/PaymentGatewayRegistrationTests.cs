using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Services.PaymentGateways;
using BoardingHouse.Domain.Entities.Enums;
using BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;
using BoardingHouse.Infrastructure.Services.PaymentGateways.VnPay;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Services;

public class PaymentGatewayRegistrationTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>
{
    // OnlinePaymentService picks the adapter with SingleOrDefault: a gateway registered twice would break every payment
    [Fact]
    public void EveryGateway_HasExactlyOneAdapter()
    {
        using var scope = factory.Services.CreateScope();

        var gateways = scope.ServiceProvider.GetServices<IPaymentGateway>().ToList();

        Assert.Equal(Enum.GetValues<PaymentGateway>().Order(), gateways.Select(g => g.Gateway).Order());
        Assert.Single(gateways.OfType<VnPayGateway>());
        Assert.Single(gateways.OfType<MoMoGateway>());
    }
}
