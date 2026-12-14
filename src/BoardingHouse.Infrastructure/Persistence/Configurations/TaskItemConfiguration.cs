using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class TaskItemConfiguration : IEntityTypeConfiguration<TaskItem>
{
    public void Configure(EntityTypeBuilder<TaskItem> builder)
    {
        builder.HasIndex(t => new { t.OrganizationId, t.SourceKey })
            .IsUnique()
            .HasFilter("deleted_at IS NULL AND status IN ('OPEN', 'IN_PROGRESS')")
            .HasDatabaseName(UniqueIndexNames.TaskOrganizationIdSourceKey);

        builder.HasIndex(t => new { t.OrganizationId, t.Status, t.DueDate });

        builder.Property(t => t.Kind).HasMaxLength(TaskKinds.MaxLength);
        builder.Property(t => t.SourceKey).HasMaxLength(TaskItem.SourceKeyMaxLength);
        builder.Property(t => t.Title).HasMaxLength(TaskItem.TitleMaxLength);
        builder.Property(t => t.Description).HasMaxLength(TaskItem.DescriptionMaxLength);
        builder.Property(t => t.EntityType).HasMaxLength(TaskEntityTypes.MaxLength);

        builder.Property(t => t.Source)
            .HasConversion(TaskSourceDbValueConverter.Instance)
            .HasMaxLength(10);

        builder.Property(t => t.Status)
            .HasConversion(TaskItemStatusDbValueConverter.Instance)
            .HasMaxLength(20)
            .HasDefaultValue(TaskItemStatus.Open);

        // No HasDefaultValue: Low is the enum's CLR default (0), so EF would leave the column out and the DB
        // default would store a Low task as NORMAL. The entity always sets Priority.
        builder.Property(t => t.Priority)
            .HasConversion(TaskPriorityDbValueConverter.Instance)
            .HasMaxLength(10);

        builder.Property(t => t.Metadata)
            .HasConversion(TaskMetadataDbValueConverter.Instance, TaskMetadataDbValueConverter.Comparer)
            .HasColumnType("jsonb");

        builder.HasOne(t => t.Organization)
            .WithMany()
            .HasForeignKey(t => t.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.Property)
            .WithMany()
            .HasForeignKey(t => t.PropertyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.Room)
            .WithMany()
            .HasForeignKey(t => t.RoomId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.Assignee)
            .WithMany()
            .HasForeignKey(t => t.AssigneeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.ClosedBy)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(t => t.StatusHistories)
            .WithOne(h => h.TaskItem)
            .HasForeignKey(h => h.TaskId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("ck_tasks_source_key", "(source = 'SYSTEM') = (source_key IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_tasks_closed", "(status IN ('DONE', 'RESOLVED', 'CANCELLED')) = (closed_at IS NOT NULL)");
            t.HasCheckConstraint("ck_tasks_room_property", "room_id IS NULL OR property_id IS NOT NULL");
        });
    }
}
