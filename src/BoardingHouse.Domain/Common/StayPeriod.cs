namespace BoardingHouse.Domain.Common;

// The days a tenant lived in a lease's room: from the day they moved in to the day they left (null = still there).
// A tenant who moved out and came back has one StayPeriod per lease_tenants row.
public readonly record struct StayPeriod(DateOnly From, DateOnly? To)
{
    public bool Covers(BillingPeriod period) => From <= period.To && (To is null || To >= period.From);
}
