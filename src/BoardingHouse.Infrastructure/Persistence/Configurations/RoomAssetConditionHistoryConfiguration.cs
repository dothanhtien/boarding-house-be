using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class RoomAssetConditionHistoryConfiguration : IEntityTypeConfiguration<RoomAssetConditionHistory>
{
    public void Configure(EntityTypeBuilder<RoomAssetConditionHistory> builder)
    {
        builder.HasIndex(h => new { h.AssetId, h.ChangedAt, h.Id });

        builder.Property(h => h.OldCondition)
            .HasConversion(AssetConditionDbValueConverter.Instance)
            .HasMaxLength(20);

        builder.Property(h => h.NewCondition)
            .HasConversion(AssetConditionDbValueConverter.Instance)
            .HasMaxLength(20);

        // ClientNoAction: soft-deleting an asset while its histories are tracked (to remove their photos) must not
        // touch them; Restrict makes SaveChanges throw "association has been severed". The DB refuses hard deletes.
        builder.HasOne(h => h.Asset)
            .WithMany(a => a.ConditionHistories)
            .HasForeignKey(h => h.AssetId)
            .OnDelete(DeleteBehavior.ClientNoAction);

        builder.HasQueryFilter(h => h.Asset!.DeletedAt == null);
    }
}
