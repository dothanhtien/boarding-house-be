namespace BoardingHouse.Domain.Notifications;

// Stored in the database and used by the frontend for links: never rename
public static class NotificationEntityTypes
{
    public const int MaxLength = 50;

    public const string Invoice = "invoice";
    public const string Lease = "lease";
    public const string Task = "task";
}
