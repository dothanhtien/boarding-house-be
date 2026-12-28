using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class TaskStatusHistoryConfiguration : IEntityTypeConfiguration<TaskStatusHistory>
{
    public void Configure(EntityTypeBuilder<TaskStatusHistory> builder)
    {
        builder.HasIndex(h => new { h.TaskId, h.ChangedAt });

        builder.Property(h => h.OldStatus)
            .HasConversion(TaskItemStatusDbValueConverter.Instance)
            .HasMaxLength(20);

        builder.Property(h => h.NewStatus)
            .HasConversion(TaskItemStatusDbValueConverter.Instance)
            .HasMaxLength(20);

        builder.Property(h => h.Reason).HasMaxLength(TaskItem.CancelReasonMaxLength);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(h => h.ChangedBy)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(h => h.TaskItem!.DeletedAt == null);
    }
}
