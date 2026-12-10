using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class LeaseStatusDbValueConverter
{
    public static readonly ValueConverter<LeaseStatus, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<LeaseStatus, string>
        {
            [LeaseStatus.Draft] = "DRAFT",
            [LeaseStatus.Active] = "ACTIVE",
            [LeaseStatus.Expired] = "EXPIRED",
            [LeaseStatus.Terminated] = "TERMINATED"
        });
}
