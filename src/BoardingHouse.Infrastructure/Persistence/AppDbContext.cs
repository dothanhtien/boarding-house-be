using System.Linq.Expressions;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence.Interceptors;

namespace BoardingHouse.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<DepositReturn> DepositReturns => Set<DepositReturn>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceGenerationRun> InvoiceGenerationRuns => Set<InvoiceGenerationRun>();
    public DbSet<InvoiceItem> InvoiceItems => Set<InvoiceItem>();
    public DbSet<InvoiceNumberSequence> InvoiceNumberSequences => Set<InvoiceNumberSequence>();
    public DbSet<InvoiceReminder> InvoiceReminders => Set<InvoiceReminder>();
    public DbSet<InvoiceStatusHistory> InvoiceStatusHistories => Set<InvoiceStatusHistory>();
    public DbSet<Lease> Leases => Set<Lease>();
    public DbSet<LeaseExpiryNotice> LeaseExpiryNotices => Set<LeaseExpiryNotice>();
    public DbSet<LeaseStatusHistory> LeaseStatusHistories => Set<LeaseStatusHistory>();
    public DbSet<LeaseTenant> LeaseTenants => Set<LeaseTenant>();
    public DbSet<LeaseUtilityService> LeaseUtilityServices => Set<LeaseUtilityService>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<MessageDelivery> MessageDeliveries => Set<MessageDelivery>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    public DbSet<OrganizationPaymentGateway> OrganizationPaymentGateways => Set<OrganizationPaymentGateway>();
    public DbSet<OrganizationPaymentGatewayCredentialHistory> OrganizationPaymentGatewayCredentialHistories =>
        Set<OrganizationPaymentGatewayCredentialHistory>();
    public DbSet<OrganizationSettings> OrganizationSettings => Set<OrganizationSettings>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<RoomAmenity> RoomAmenities => Set<RoomAmenity>();
    public DbSet<RoomAsset> RoomAssets => Set<RoomAsset>();
    public DbSet<RoomAssetConditionHistory> RoomAssetConditionHistories => Set<RoomAssetConditionHistory>();
    public DbSet<RoomAssetConditionHistoryMedia> RoomAssetConditionHistoryMedia => Set<RoomAssetConditionHistoryMedia>();
    public DbSet<RoomMedia> RoomMedia => Set<RoomMedia>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<TaskNotice> TaskNotices => Set<TaskNotice>();
    public DbSet<TaskStatusHistory> TaskStatusHistories => Set<TaskStatusHistory>();
    public DbSet<TenantProfile> TenantProfiles => Set<TenantProfile>();
    public DbSet<User> Users => Set<User>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UtilityReading> UtilityReadings => Set<UtilityReading>();
    public DbSet<UtilityService> UtilityServices => Set<UtilityService>();

    // ASP.NET Core Data Protection key ring (AddInfrastructure → PersistKeysToDbContext): encrypts the payment
    // gateway secrets. Losing these rows makes every saved secret unreadable — never truncate or delete them.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.AddInterceptors(TimestampPrecisionSaveChangesInterceptor.Instance);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType))
            {
                modelBuilder.Entity(entityType.ClrType)
                    .HasQueryFilter(BuildSoftDeleteFilter(entityType.ClrType));
            }

            if (typeof(Entity).IsAssignableFrom(entityType.ClrType))
            {
                modelBuilder.Entity(entityType.ClrType)
                    .Property(nameof(Entity.Id))
                    .HasDefaultValueSql("gen_random_uuid()")
                    .ValueGeneratedNever();
            }
        }
    }

    private static LambdaExpression BuildSoftDeleteFilter(Type entityType)
    {
        var parameter = Expression.Parameter(entityType, "e");
        var property = Expression.Property(parameter, nameof(ISoftDeletable.DeletedAt));
        var condition = Expression.Equal(property, Expression.Constant(null, typeof(DateTimeOffset?)));
        return Expression.Lambda(condition, parameter);
    }
}
