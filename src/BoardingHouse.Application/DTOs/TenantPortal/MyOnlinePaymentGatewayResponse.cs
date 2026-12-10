using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.DTOs.TenantPortal;

public record MyOnlinePaymentGatewayResponse
{
    public required PaymentGateway Gateway { get; init; }
}
