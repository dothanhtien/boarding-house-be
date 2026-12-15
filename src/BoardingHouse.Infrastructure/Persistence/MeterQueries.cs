using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Infrastructure.Persistence;

internal sealed class RoomMeter
{
    public required Guid RoomId { get; init; }
    public required UtilityService Service { get; init; }
}

internal static class MeterQueries
{
    public static IQueryable<RoomMeter> Of(AppDbContext context, IQueryable<Room> rooms) =>
        from room in rooms
        from service in context.UtilityServices
        where service.PropertyId == room.PropertyId
            && service.BillingMethod == UtilityBillingMethod.Metered
            && (service.IsActive
                || context.LeaseUtilityServices.Any(s => s.ServiceId == service.Id
                    && s.IsActive
                    && s.Lease!.RoomId == room.Id
                    && s.Lease.Status == LeaseStatus.Active))
        select new RoomMeter { RoomId = room.Id, Service = service };
}
