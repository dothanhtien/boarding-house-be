using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> builder)
    {
        builder.HasIndex(t => t.UserId).IsUnique().HasDatabaseName(UniqueIndexNames.PasswordResetTokenUserId);
        builder.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName(UniqueIndexNames.PasswordResetTokenTokenHash);

        builder.Property(t => t.Email).HasMaxLength(255);
        builder.Property(t => t.TokenHash).HasMaxLength(PasswordResetToken.TokenHashLength).IsFixedLength();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
