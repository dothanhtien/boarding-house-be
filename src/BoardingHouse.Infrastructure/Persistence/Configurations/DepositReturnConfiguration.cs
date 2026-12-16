using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class DepositReturnConfiguration : IEntityTypeConfiguration<DepositReturn>
{
    public void Configure(EntityTypeBuilder<DepositReturn> builder)
    {
        builder.HasIndex(d => d.LeaseId)
            .IsUnique()
            .HasFilter("status <> 'CANCELLED'")
            .HasDatabaseName(UniqueIndexNames.DepositReturnLeaseIdLive);

        builder.HasIndex(d => new { d.OrganizationId, d.Status });

        builder.Property(d => d.Status)
            .HasConversion(DepositReturnStatusDbValueConverter.Instance)
            .HasMaxLength(20)
            .HasDefaultValue(DepositReturnStatus.Pending);

        builder.Property(d => d.DepositOriginal).HasColumnType("decimal(18,2)");
        builder.Property(d => d.DeductionAmount).HasColumnType("decimal(18,2)");
        builder.Property(d => d.ReturnedAmount).HasColumnType("decimal(18,2)");
        builder.Property(d => d.DeductionReason).HasMaxLength(DepositReturn.DeductionReasonMaxLength);
        builder.Property(d => d.Note).HasMaxLength(DepositReturn.NoteMaxLength);

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(d => d.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(d => d.Lease)
            .WithMany()
            .HasForeignKey(d => d.LeaseId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(d => d.ProcessedBy)
            .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("ck_deposit_returns_deposit_original", "deposit_original > 0");
            t.HasCheckConstraint(
                "ck_deposit_returns_deduction_amount", "deduction_amount >= 0 AND deduction_amount <= deposit_original");
            t.HasCheckConstraint(
                "ck_deposit_returns_deduction_reason", "deduction_amount = 0 OR deduction_reason IS NOT NULL");
            t.HasCheckConstraint(
                "ck_deposit_returns_completed",
                "(status = 'COMPLETED') = (returned_amount IS NOT NULL AND returned_at IS NOT NULL AND processed_by IS NOT NULL)"
                + " AND (returned_amount IS NULL OR returned_amount = deposit_original - deduction_amount)");
        });
    }
}
