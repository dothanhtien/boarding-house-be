using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class InvoiceReminderConfiguration : IEntityTypeConfiguration<InvoiceReminder>
{
    public void Configure(EntityTypeBuilder<InvoiceReminder> builder)
    {
        builder.HasIndex(r => new { r.InvoiceId, r.CreatedAt });

        builder.Property(r => r.Channel)
            .HasConversion(NotificationChannelDbValueConverter.Instance)
            .HasMaxLength(20);

        builder.HasOne(r => r.Invoice)
            .WithMany(i => i.Reminders)
            .HasForeignKey(r => r.InvoiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(r => r.Invoice!.DeletedAt == null);
    }
}
