using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Queries;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries;

public class NotificationRecipientQueries(AppDbContext context) : INotificationRecipientQueries
{
    public async Task<List<InvoiceRecipientResponse>> ListInvoiceRecipientsAsync(
        Guid invoiceId, DateOnly today, CancellationToken cancellationToken = default)
    {
        // Loaded as entities: CanReceiveEmail is a rule of User
        var viewers = await TenantStays.StaysThatSeeInvoice(context, invoiceId)
            .Join(
                context.Users.Where(u => u.DeletedAt == null && u.IsActive),
                stay => stay.UserId,
                user => user.Id,
                (stay, user) => new { stay.To, User = user })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var living = viewers.Where(v => v.To is null || v.To >= today).ToList();
        var lastDay = viewers.Max(v => v.To);
        var recipients = living.Count > 0 ? living : viewers.Where(v => v.To == lastDay);

        return recipients
            .Select(v => v.User)
            // One row per stay: a tenant may have left and come back
            .DistinctBy(u => u.Id)
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Id)
            .Select(u => new InvoiceRecipientResponse
            {
                UserId = u.Id,
                FullName = u.FullName,
                CanReceiveEmail = u.CanReceiveEmail
            })
            .ToList();
    }

    public Task<List<Guid>> ListPaymentRecipientIdsAsync(
        Guid invoiceId, Guid? payerUserId, CancellationToken cancellationToken = default) =>
        TenantStays.StaysThatSeeInvoice(context, invoiceId)
            .Where(s => s.IsRepresentative || s.UserId == payerUserId)
            .Join(
                context.Users.Where(u => u.DeletedAt == null && u.IsActive),
                stay => stay.UserId,
                user => user.Id,
                (_, user) => user.Id)
            .Distinct()
            .ToListAsync(cancellationToken);

    public Task<List<Guid>> ListRepresentativeIdsAsync(Guid leaseId, CancellationToken cancellationToken = default) =>
        context.LeaseTenants
            .IgnoreQueryFilters()
            .Where(t => t.LeaseId == leaseId
                && t.DeletedAt == null
                && t.IsRepresentative
                && t.User!.DeletedAt == null
                && t.User.IsActive)
            .Select(t => t.UserId)
            .ToListAsync(cancellationToken);

    public Task<List<Guid>> ListOrganizationAdminIdsAsync(Guid organizationId, CancellationToken cancellationToken = default) =>
        context.OrganizationMembers
            .Where(m => m.OrganizationId == organizationId
                && m.Role!.Slug == RoleSlugs.OrganizationAdmin
                && m.Role.IsActive
                && m.User!.IsActive)
            .Select(m => m.UserId)
            .ToListAsync(cancellationToken);

    // A deleted room or property still names the lease it was rented under
    public Task<NotificationRoom> GetRoomOfLeaseAsync(Guid leaseId, CancellationToken cancellationToken = default) =>
        context.Leases
            .IgnoreQueryFilters()
            .Where(l => l.Id == leaseId)
            .Select(l => new NotificationRoom(l.Room!.RoomNumber, l.Room.Property!.Name))
            .SingleAsync(cancellationToken);

    public Task<NotificationRoom> GetRoomAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        context.Rooms
            .IgnoreQueryFilters()
            .Where(r => r.Id == roomId)
            .Select(r => new NotificationRoom(r.RoomNumber, r.Property!.Name))
            .SingleAsync(cancellationToken);
}
