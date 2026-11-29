namespace BoardingHouse.Domain.Entities.Enums;

public static class PaymentGatewayExtensions
{
    public static PaymentMethod ToPaymentMethod(this PaymentGateway gateway) => gateway switch
    {
        PaymentGateway.VnPay => PaymentMethod.VnPay,
        PaymentGateway.Momo => PaymentMethod.Momo,
        _ => throw new ArgumentOutOfRangeException(nameof(gateway), gateway, "Unknown payment gateway")
    };

    public static bool UsesAccessKey(this PaymentGateway gateway) => gateway == PaymentGateway.Momo;
}
