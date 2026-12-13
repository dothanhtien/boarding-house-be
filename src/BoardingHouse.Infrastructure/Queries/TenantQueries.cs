using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Queries;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries;

public class TenantQueries(AppDbContext context) : ITenantQueries
{
    public async Task<TenantResponse?> GetAsync(
        Guid userId, IReadOnlySet<Guid>? allowedOrganizationIds, CancellationToken cancellationToken = default)
    {
        var tenant = await context.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(TenantResponseMappings.Projection)
            .FirstOrDefaultAsync(cancellationToken);

        if (tenant is null)
        {
            return null;
        }

        return tenant with
        {
            Profile = await GetProfileAsync(userId, cancellationToken),
            Leases = await ListLeasesAsync(userId, allowedOrganizationIds, cancellationToken)
        };
    }

    public Task<TenantProfileResponse?> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default) =>
        context.TenantProfiles
            .Where(p => p.UserId == userId)
            .Select(TenantResponseMappings.ProfileProjection)
            .FirstOrDefaultAsync(cancellationToken);

    private Task<List<TenantLeaseResponse>> ListLeasesAsync(
        Guid userId, IReadOnlySet<Guid>? allowedOrganizationIds, CancellationToken cancellationToken)
    {
        // A soft-deleted room still shows on the leases it was rented through
        var leases = context.Leases
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(l => l.DeletedAt == null && l.Tenants.Any(t => t.UserId == userId && t.DeletedAt == null));

        if (allowedOrganizationIds is not null)
        {
            leases = leases.Where(l => allowedOrganizationIds.Contains(l.OrganizationId));
        }

        return leases
            .OrderByDescending(l => l.StartDate)
            .ThenBy(l => l.Id)
            .Select(l => new TenantLeaseResponse
            {
                LeaseId = l.Id,
                LeaseCode = l.LeaseCode,
                OrganizationId = l.OrganizationId,
                RoomId = l.RoomId,
                RoomNumber = l.Room!.RoomNumber,
                Status = l.Status,
                StartDate = l.StartDate,
                EndDate = l.EndDate
            })
            .ToListAsync(cancellationToken);
    }
}
