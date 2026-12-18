using System.Linq.Expressions;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence.Interceptors;

namespace BoardingHouse.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationSettings> OrganizationSettings => Set<OrganizationSettings>();
    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<RoomAmenity> RoomAmenities => Set<RoomAmenity>();
    public DbSet<UtilityService> UtilityServices => Set<UtilityService>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<RoomAsset> RoomAssets => Set<RoomAsset>();
    public DbSet<RoomAssetConditionHistory> RoomAssetConditionHistories => Set<RoomAssetConditionHistory>();
    public DbSet<RoomMedia> RoomMedia => Set<RoomMedia>();
    public DbSet<RoomAssetConditionHistoryMedia> RoomAssetConditionHistoryMedia => Set<RoomAssetConditionHistoryMedia>();
    public DbSet<Lease> Leases => Set<Lease>();
    public DbSet<LeaseTenant> LeaseTenants => Set<LeaseTenant>();
    public DbSet<LeaseStatusHistory> LeaseStatusHistories => Set<LeaseStatusHistory>();
    public DbSet<LeaseUtilityService> LeaseUtilityServices => Set<LeaseUtilityService>();
    public DbSet<UtilityReading> UtilityReadings => Set<UtilityReading>();
    public DbSet<TenantProfile> TenantProfiles => Set<TenantProfile>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceItem> InvoiceItems => Set<InvoiceItem>();
    public DbSet<InvoiceStatusHistory> InvoiceStatusHistories => Set<InvoiceStatusHistory>();
    public DbSet<InvoiceNumberSequence> InvoiceNumberSequences => Set<InvoiceNumberSequence>();
    public DbSet<InvoiceGenerationRun> InvoiceGenerationRuns => Set<InvoiceGenerationRun>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<DepositReturn> DepositReturns => Set<DepositReturn>();
    public DbSet<OrganizationPaymentGateway> OrganizationPaymentGateways => Set<OrganizationPaymentGateway>();
    public DbSet<OrganizationPaymentGatewayCredentialHistory> OrganizationPaymentGatewayCredentialHistories =>
        Set<OrganizationPaymentGatewayCredentialHistory>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<TaskStatusHistory> TaskStatusHistories => Set<TaskStatusHistory>();
    public DbSet<MessageDelivery> MessageDeliveries => Set<MessageDelivery>();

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
