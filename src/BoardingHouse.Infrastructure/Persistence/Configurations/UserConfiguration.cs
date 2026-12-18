using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.HasIndex(u => u.Email).IsUnique()
            .HasFilter("email IS NOT NULL AND deleted_at IS NULL")
            .HasDatabaseName(UniqueIndexNames.UserEmail);

        builder.HasIndex(u => u.Phone).IsUnique()
            .HasFilter("phone IS NOT NULL AND phone != '' AND deleted_at IS NULL")
            .HasDatabaseName(UniqueIndexNames.UserPhone);

        builder.HasIndex(u => u.IsActive);

        builder.Property(u => u.Email).HasMaxLength(255);
        builder.Property(u => u.Phone).HasMaxLength(20);
        builder.Property(u => u.FullName).HasMaxLength(255);
        builder.Property(u => u.EmailVerificationRequired).HasDefaultValue(false);
    }
}
