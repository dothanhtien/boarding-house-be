namespace BoardingHouse.Domain.Tasks;

public static class TaskKinds
{
    public const int MaxLength = 50;

    public const string Manual = "manual";
    public const string MissingUtilityReading = "missing-utility-reading";
    public const string OverdueInvoice = "overdue-invoice";
    public const string ExpiringLease = "expiring-lease";
    public const string UnactivatedLease = "unactivated-lease";
}
