using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

// Maps the private fields behind Property.LateFee / OrganizationSettings.LateFee
public static class LateFeePolicyMapping
{
    public static void Configure<TEntity>(EntityTypeBuilder<TEntity> builder) where TEntity : class
    {
        builder.Ignore(nameof(Property.LateFee));
        builder.Property<LateFeeType?>("_lateFeeType")
            .HasColumnName("late_fee_type")
            .HasConversion(LateFeeTypeDbValueConverter.Instance)
            .HasMaxLength(20);
        builder.Property<decimal?>("_lateFeeValue").HasColumnName("late_fee_value").HasColumnType("decimal(18,2)");
        builder.Property<int?>("_lateFeeGraceDays").HasColumnName("late_fee_grace_days");
    }
}
