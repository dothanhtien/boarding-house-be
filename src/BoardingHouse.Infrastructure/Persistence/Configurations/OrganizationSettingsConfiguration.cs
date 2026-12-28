using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class OrganizationSettingsConfiguration : IEntityTypeConfiguration<OrganizationSettings>
{
    public void Configure(EntityTypeBuilder<OrganizationSettings> builder)
    {
        builder.HasKey(s => s.OrganizationId);

        LateFeePolicyMapping.Configure(builder);
        builder.Property(s => s.VatRate).HasColumnType("decimal(5,2)");
        builder.Property(s => s.Currency).HasMaxLength(3).HasDefaultValue("VND");
        builder.Property(s => s.AutoGenerateInvoices).HasDefaultValue(false);
        builder.Property(s => s.AutoSendInvoices).HasDefaultValue(false);
        builder.Property(s => s.BankAccountNumber).HasMaxLength(50);
        builder.Property(s => s.BankName).HasMaxLength(100);
        builder.Property(s => s.BankAccountName).HasMaxLength(100);
        builder.Property(s => s.BankBin).HasMaxLength(OrganizationSettings.BankBinLength);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "ck_organization_settings_default_billing_day",
                "default_billing_day IS NULL OR (default_billing_day BETWEEN 1 AND 28)");
            t.HasCheckConstraint(
                "ck_organization_settings_late_fee_pair",
                "(late_fee_type IS NULL) = (late_fee_value IS NULL)");
            t.HasCheckConstraint(
                "ck_organization_settings_bank_bin_account",
                "bank_bin IS NULL OR bank_account_number IS NOT NULL");
            t.HasCheckConstraint(
                "ck_organization_settings_invoice_reminder_days_before",
                "invoice_reminder_days_before IS NULL OR (invoice_reminder_days_before BETWEEN 1 AND 15)");
        });

        builder.HasOne(s => s.Organization)
            .WithOne()
            .HasForeignKey<OrganizationSettings>(s => s.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(s => s.Organization!.DeletedAt == null);
    }
}
