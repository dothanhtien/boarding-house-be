using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class MessageDeliveryConfiguration : IEntityTypeConfiguration<MessageDelivery>
{
    public void Configure(EntityTypeBuilder<MessageDelivery> builder)
    {
        builder.HasIndex(d => new { d.UserId, d.CreatedAt });
        builder.HasIndex(d => new { d.Channel, d.Recipient, d.CreatedAt });

        builder.Property(d => d.Channel)
            .HasConversion(MessageChannelDbValueConverter.Instance)
            .HasMaxLength(20);

        builder.Property(d => d.Kind)
            .HasConversion(MessageKindDbValueConverter.Instance)
            .HasMaxLength(40);

        builder.Property(d => d.BodyFormat)
            .HasConversion(MessageBodyFormatDbValueConverter.Instance)
            .HasMaxLength(10);

        builder.Property(d => d.Status)
            .HasConversion(MessageDeliveryStatusDbValueConverter.Instance)
            .HasMaxLength(20);

        builder.Property(d => d.Recipient).HasMaxLength(MessageDelivery.RecipientMaxLength);
        builder.Property(d => d.Sender).HasMaxLength(MessageDelivery.SenderMaxLength);
        builder.Property(d => d.Subject).HasMaxLength(MessageDelivery.SubjectMaxLength);
        builder.Property(d => d.Body).HasColumnType("text");
        builder.Property(d => d.ProviderMessageId).HasMaxLength(MessageDelivery.ProviderMessageIdMaxLength);
        builder.Property(d => d.RedirectedTo).HasMaxLength(MessageDelivery.RecipientMaxLength);
        builder.Property(d => d.Error).HasMaxLength(MessageDelivery.ErrorMaxLength);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // The log is kept forever, the notification is purged
        builder.HasOne<Notification>()
            .WithMany()
            .HasForeignKey(d => d.NotificationId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
