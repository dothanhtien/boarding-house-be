using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class PaymentGatewayDbValueConverter
{
    public static readonly ValueConverter<PaymentGateway, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<PaymentGateway, string>
        {
            [PaymentGateway.VnPay] = "VNPAY",
            [PaymentGateway.Momo] = "MOMO"
        });
}
