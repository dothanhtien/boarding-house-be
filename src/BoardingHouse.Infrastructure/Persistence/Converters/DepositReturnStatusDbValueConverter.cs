using BoardingHouse.Domain.Payments;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class DepositReturnStatusDbValueConverter
{
    public static readonly ValueConverter<DepositReturnStatus, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<DepositReturnStatus, string>
        {
            [DepositReturnStatus.Pending] = "PENDING",
            [DepositReturnStatus.Completed] = "COMPLETED",
            [DepositReturnStatus.Cancelled] = "CANCELLED"
        });
}
