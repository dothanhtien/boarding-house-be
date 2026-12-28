using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class LeaseExpiryNoticeConfiguration : IEntityTypeConfiguration<LeaseExpiryNotice>
{
    public void Configure(EntityTypeBuilder<LeaseExpiryNotice> builder)
    {
        builder.HasIndex(n => new { n.LeaseId, n.EndDate, n.DaysBefore })
            .IsUnique()
            .HasDatabaseName(UniqueIndexNames.LeaseExpiryNoticeLeaseIdEndDateDaysBefore);

        builder.HasOne<Lease>()
            .WithMany()
            .HasForeignKey(n => n.LeaseId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
