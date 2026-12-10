using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.DTOs.PaymentGateways;

public record CreateOnlineCheckoutRequest
{
    public PaymentGateway? Gateway { get; init; }
}
