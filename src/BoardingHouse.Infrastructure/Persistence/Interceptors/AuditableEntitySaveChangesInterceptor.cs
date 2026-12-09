using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using BoardingHouse.Domain.Common;
using BoardingHouse.Application.Common.CurrentUser;

namespace BoardingHouse.Infrastructure.Persistence.Interceptors;

public class AuditableEntitySaveChangesInterceptor(
    ICurrentUserAccessor currentUserAccessor,
    ILogger<AuditableEntitySaveChangesInterceptor> logger) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ApplyAuditInfo(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ApplyAuditInfo(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void ApplyAuditInfo(DbContext? context)
    {
        if (context is null) return;

        var now = DateTimeOffset.UtcNow;
        // A system write wins over the signed-in user: the gateway result a tenant forwards from the return page is
        // applied by the system, not by the tenant
        var userId = currentUserAccessor.IsSystemActor ? SentinelActors.System : currentUserAccessor.User?.Id;
        var warnedEntities = new HashSet<object>();

        ConvertDeletesToSoftDeletes(context, now, userId, warnedEntities);
        UpdateAuditFields(context, now, userId, warnedEntities);
    }

    private void ConvertDeletesToSoftDeletes(DbContext context, DateTimeOffset now, Guid? userId, HashSet<object> warnedEntities)
    {
        foreach (var entry in context.ChangeTracker.Entries<ISoftDeletable>())
        {
            if (entry.State == EntityState.Deleted)
            {
                var deletedByExplicitlySet = IsExplicitlySet(entry.Property(e => e.DeletedBy));
                entry.State = EntityState.Modified;
                entry.Property(e => e.DeletedAt).CurrentValue = now;
                if (!deletedByExplicitlySet)
                {
                    if (userId is not null)
                    {
                        entry.Property(e => e.DeletedBy).CurrentValue = userId;
                    }
                    else if (warnedEntities.Add(entry.Entity))
                    {
                        logger.LogWarning("Soft-deleting {EntityType} without a current user — DeletedBy left null", entry.Entity.GetType().Name);
                    }
                }
            }
        }
    }

    private void UpdateAuditFields(DbContext context, DateTimeOffset now, Guid? userId, HashSet<object> warnedEntities)
    {
        foreach (var entry in context.ChangeTracker.Entries<IUpdateAuditable>())
        {
            switch (entry.State)
            {
                case EntityState.Added when entry.Entity is IAuditable auditable:
                    entry.Property(nameof(IAuditable.CreatedAt)).CurrentValue = now;
                    if (auditable.CreatedBy == Guid.Empty)
                    {
                        entry.Property(nameof(IAuditable.CreatedBy)).CurrentValue = userId
                            ?? throw new InvalidOperationException($"Creating {entry.Entity.GetType().Name} without a current user or CreatedBy");
                    }
                    break;
                case EntityState.Modified:
                    entry.Property(e => e.UpdatedAt).CurrentValue = now;
                    if (!IsExplicitlySet(entry.Property(e => e.UpdatedBy)))
                    {
                        if (userId is not null)
                        {
                            entry.Property(e => e.UpdatedBy).CurrentValue = userId;
                        }
                        else if (warnedEntities.Add(entry.Entity))
                        {
                            logger.LogWarning("Updating {EntityType} without a current user — UpdatedBy left null", entry.Entity.GetType().Name);
                        }
                    }
                    break;
            }
        }
    }

    private static bool IsExplicitlySet(Microsoft.EntityFrameworkCore.ChangeTracking.PropertyEntry property) =>
        !Equals(property.CurrentValue, property.OriginalValue);
}
