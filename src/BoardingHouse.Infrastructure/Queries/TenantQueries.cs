using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class TenantQueries(AppDbContext context) : ITenantQueries
{
    private static readonly Dictionary<string, Expression<Func<User, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = u => u.FullName,
        ["fullName"] = u => u.FullName,
        ["createdAt"] = u => u.CreatedAt
    };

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

    public async Task<PagedResult<TenantListItemResponse>> SearchAsync(
        TenantListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        DateOnly today,
        CancellationToken cancellationToken = default)
    {
        var listed = ListedStays(Stays(query.PropertyId, organizationId, allowedOrganizationIds, today));

        // IgnoreQueryFilters in Stays applies to the whole query, users included
        var users = context.Users.Where(u => u.DeletedAt == null && listed.Any(s => s.UserId == u.Id));

        users = query.Status switch
        {
            TenantStayStatus.Current => users.Where(u => listed.Any(s => s.UserId == u.Id && s.Rank == StayRank.Current)),
            TenantStayStatus.Upcoming => users.Where(u => listed.Any(s => s.UserId == u.Id && s.Rank == StayRank.Upcoming)),
            TenantStayStatus.Past => users.Where(u => listed.Any(s => s.UserId == u.Id && s.Rank >= StayRank.Past)),
            _ => users
        };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var pattern = LikePattern.Contains(term);
            var phonePattern = PhoneLikePattern.Contains(term);
            var roomNumber = term.ToLowerInvariant();
            users = users.Where(u =>
                EF.Functions.ILike(u.FullName, pattern, LikePattern.EscapeCharacter) ||
                EF.Functions.ILike(u.Email!, pattern, LikePattern.EscapeCharacter) ||
                (phonePattern != null && EF.Functions.Like(u.Phone!, phonePattern, LikePattern.EscapeCharacter)) ||
                listed.Any(s => s.UserId == u.Id && s.RoomNumber.ToLower() == roomNumber));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        var page = await users.ToPagedResultAsync(
            query,
            sortField,
            query.SortOrder,
            q => q.Select(u => new TenantRow
            {
                Id = u.Id,
                FullName = u.FullName,
                Phone = u.Phone,
                Email = u.Email,
                IsActive = u.IsActive,
                Rank = listed.Where(s => s.UserId == u.Id).Min(s => s.Rank)
            }),
            cancellationToken);

        var userIds = page.Items.Select(u => u.Id).ToList();
        var stays = await listed
            .Where(s => userIds.Contains(s.UserId))
            .OrderByDescending(s => s.From)
            .ThenBy(s => s.LeaseTenantId)
            .ToListAsync(cancellationToken);
        var staysByUser = stays.ToLookup(s => s.UserId, ToStayResponse);

        return new PagedResult<TenantListItemResponse>
        {
            Items = page.Items
                .Select(u => new TenantListItemResponse
                {
                    Id = u.Id,
                    FullName = u.FullName,
                    Phone = u.Phone,
                    Email = u.Email,
                    IsActive = u.IsActive,
                    Status = ToStatus(u.Rank),
                    Stays = staysByUser[u.Id].ToList()
                })
                .ToList(),
            Page = page.Page,
            PageSize = page.PageSize,
            TotalItems = page.TotalItems
        };
    }

    private IQueryable<Stay> Stays(
        Guid? propertyId, Guid? organizationId, IReadOnlySet<Guid>? allowedOrganizationIds, DateOnly today)
    {
        var tenants = context.LeaseTenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.DeletedAt == null && t.Lease!.DeletedAt == null);

        if (organizationId is not null)
        {
            tenants = tenants.Where(t => t.Lease!.OrganizationId == organizationId);
        }
        else if (allowedOrganizationIds is not null)
        {
            tenants = tenants.Where(t => allowedOrganizationIds.Contains(t.Lease!.OrganizationId));
        }

        if (propertyId is not null)
        {
            tenants = tenants.Where(t => t.Lease!.Room!.PropertyId == propertyId);
        }

        return tenants.Select(t => new Stay
        {
            LeaseTenantId = t.Id,
            UserId = t.UserId,
            LeaseId = t.LeaseId,
            LeaseCode = t.Lease!.LeaseCode,
            LeaseStatus = t.Lease.Status,
            OrganizationId = t.Lease.OrganizationId,
            PropertyId = t.Lease.Room!.PropertyId,
            PropertyName = t.Lease.Room.Property!.Name,
            RoomId = t.Lease.RoomId,
            RoomNumber = t.Lease.Room.RoomNumber,
            IsRepresentative = t.IsRepresentative,
            From = t.JoinedDate ?? t.Lease.StartDate,
            To = t.LeftDate,
            // Current: same rule as HasActiveLease in UserQueries. Cancelled: mirrors Lease.EndedBeforeStart
            Rank = t.Lease.Status == LeaseStatus.Active
                    && (t.JoinedDate ?? t.Lease.StartDate) <= today
                    && (t.LeftDate == null || t.LeftDate >= today) ? StayRank.Current
                : t.Lease.Status == LeaseStatus.Draft
                    || (t.Lease.Status == LeaseStatus.Active && (t.JoinedDate ?? t.Lease.StartDate) > today) ? StayRank.Upcoming
                : t.Lease.Status == LeaseStatus.Terminated
                    && DateOnly.FromDateTime(t.Lease.TerminatedAt!.Value.UtcDateTime) < t.Lease.StartDate ? StayRank.Cancelled
                : StayRank.Past
        });
    }

    private static IQueryable<Stay> ListedStays(IQueryable<Stay> stays) =>
        stays.Where(s => !stays.Any(o => o.UserId == s.UserId
            && (o.Rank < s.Rank
                || (o.Rank == s.Rank
                    && s.Rank >= StayRank.Past
                    && (o.To > s.To || (o.To == s.To && o.LeaseTenantId > s.LeaseTenantId))))));

    private static TenantStayStatus ToStatus(int rank) => rank switch
    {
        StayRank.Current => TenantStayStatus.Current,
        StayRank.Upcoming => TenantStayStatus.Upcoming,
        _ => TenantStayStatus.Past
    };

    private static TenantStayResponse ToStayResponse(Stay stay) => new()
    {
        LeaseTenantId = stay.LeaseTenantId,
        LeaseId = stay.LeaseId,
        LeaseCode = stay.LeaseCode,
        LeaseStatus = stay.LeaseStatus,
        OrganizationId = stay.OrganizationId,
        PropertyId = stay.PropertyId,
        PropertyName = stay.PropertyName,
        RoomId = stay.RoomId,
        RoomNumber = stay.RoomNumber,
        IsRepresentative = stay.IsRepresentative,
        JoinedDate = stay.From,
        LeftDate = stay.To
    };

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

    // Lowest wins. Cancelled is shown as past, but never hides a stay that took place
    private static class StayRank
    {
        public const int Current = 0;
        public const int Upcoming = 1;
        public const int Past = 2;
        public const int Cancelled = 3;
    }

    private sealed class Stay
    {
        public required Guid LeaseTenantId { get; init; }
        public required Guid UserId { get; init; }
        public required Guid LeaseId { get; init; }
        public required string LeaseCode { get; init; }
        public required LeaseStatus LeaseStatus { get; init; }
        public required Guid OrganizationId { get; init; }
        public required Guid PropertyId { get; init; }
        public required string PropertyName { get; init; }
        public required Guid RoomId { get; init; }
        public required string RoomNumber { get; init; }
        public required bool IsRepresentative { get; init; }
        public required DateOnly From { get; init; }
        public DateOnly? To { get; init; }
        public required int Rank { get; init; }
    }

    private sealed class TenantRow
    {
        public required Guid Id { get; init; }
        public required string FullName { get; init; }
        public string? Phone { get; init; }
        public string? Email { get; init; }
        public required bool IsActive { get; init; }
        public required int Rank { get; init; }
    }
}
