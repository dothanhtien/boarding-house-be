using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class TaskNoticeConfiguration : IEntityTypeConfiguration<TaskNotice>
{
    public void Configure(EntityTypeBuilder<TaskNotice> builder)
    {
        builder.HasIndex(n => new { n.TaskId, n.Kind, n.DueDate })
            .IsUnique()
            .HasDatabaseName(UniqueIndexNames.TaskNoticeTaskIdKindDueDate);

        builder.Property(n => n.Kind)
            .HasConversion(TaskNoticeKindDbValueConverter.Instance)
            .HasMaxLength(20);

        builder.HasOne<TaskItem>()
            .WithMany()
            .HasForeignKey(n => n.TaskId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
