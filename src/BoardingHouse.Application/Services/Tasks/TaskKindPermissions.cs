using BoardingHouse.Application.Common;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Services.Tasks;

public static class TaskKindPermissions
{
    // Besides task:read, the read permission a caller needs on the task's source; null = task:read is enough.
    // A new provider kind must be added here, or nobody sees its tasks.
    public static readonly IReadOnlyDictionary<string, string?> SourceResourceByKind = new Dictionary<string, string?>
    {
        [TaskKinds.Manual] = null,
        [TaskKinds.MissingUtilityReading] = PermissionResources.UtilityReading,
        [TaskKinds.OverdueInvoice] = PermissionResources.Invoice,
        [TaskKinds.ExpiringLease] = PermissionResources.Lease,
        [TaskKinds.UnactivatedLease] = PermissionResources.Lease
    };
}
