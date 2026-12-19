using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Infrastructure.Persistence.Configurations;

public class EmailVerificationTokenConfiguration : IEntityTypeConfiguration<EmailVerificationToken>
{
    public void Configure(EntityTypeBuilder<EmailVerificationToken> builder)
    {
        builder.HasIndex(t => t.UserId).IsUnique().HasDatabaseName(UniqueIndexNames.EmailVerificationTokenUserId);
        builder.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName(UniqueIndexNames.EmailVerificationTokenTokenHash);

        builder.Property(t => t.Email).HasMaxLength(255);
        builder.Property(t => t.TokenHash).HasMaxLength(EmailVerificationToken.TokenHashLength).IsFixedLength();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
