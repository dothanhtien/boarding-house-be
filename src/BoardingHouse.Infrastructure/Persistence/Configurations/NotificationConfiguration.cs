using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.HasIndex(n => new { n.UserId, n.CreatedAt }).HasFilter("channel = 'IN_APP'");

        builder.HasIndex(n => n.UserId)
            .HasFilter("channel = 'IN_APP' AND NOT is_read")
            .HasDatabaseName("ix_notifications_user_id_unread");

        builder.HasIndex(n => new { n.Channel, n.NextAttemptAt }).HasFilter("delivery_status = 'PENDING'");

        builder.Property(n => n.Audience)
            .HasConversion(NotificationAudienceDbValueConverter.Instance)
            .HasMaxLength(10);

        builder.Property(n => n.Channel)
            .HasConversion(NotificationChannelDbValueConverter.Instance)
            .HasMaxLength(20);

        builder.Property(n => n.DeliveryStatus)
            .HasConversion(NotificationDeliveryStatusDbValueConverter.Instance)
            .HasMaxLength(20)
            .HasDefaultValue(NotificationDeliveryStatus.Pending);

        builder.Property(n => n.Title).HasMaxLength(Notification.TitleMaxLength);
        builder.Property(n => n.Content).HasColumnType("text");
        builder.Property(n => n.EntityType).HasMaxLength(NotificationEntityTypes.MaxLength);
        builder.Property(n => n.LastError).HasMaxLength(Notification.LastErrorMaxLength);
        builder.Property(n => n.AttemptCount).HasDefaultValue(0);
        builder.Property(n => n.IsRead).HasDefaultValue(false);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(n => n.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(n => n.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "ck_notifications_next_attempt", "(delivery_status = 'PENDING') = (next_attempt_at IS NOT NULL)");
            t.HasCheckConstraint("ck_notifications_entity", "(entity_type IS NULL) = (entity_id IS NULL)");
            t.HasCheckConstraint(
                "ck_notifications_read", "is_read = (read_at IS NOT NULL) AND (channel = 'IN_APP' OR NOT is_read)");
        });
    }
}
