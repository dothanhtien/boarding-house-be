using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Roles;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Media;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class UserQueries(AppDbContext context, IStorageProvider storageProvider) : IUserQueries
{
    private const int MinPhoneSearchDigits = 3;

    private static readonly Dictionary<string, Expression<Func<User, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = u => u.CreatedAt,
        ["email"] = u => u.Email!,
        ["fullName"] = u => u.FullName,
        ["createdAt"] = u => u.CreatedAt,
        ["isActive"] = u => u.IsActive
    };

    public async Task<PagedResult<UserResponse>> SearchAsync(
        UserListQuery query, DateOnly today, CancellationToken cancellationToken = default)
    {
        var users = context.Users.AsQueryable();

        if (query.IsActive is not null)
        {
            users = users.Where(u => u.IsActive == query.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var pattern = LikePattern.Contains(term);
            var phonePattern = PhoneSearchPattern(term);
            users = users.Where(u =>
                EF.Functions.ILike(u.Email!, pattern, LikePattern.EscapeCharacter) ||
                EF.Functions.ILike(u.FullName, pattern, LikePattern.EscapeCharacter) ||
                (phonePattern != null && EF.Functions.Like(u.Phone!, phonePattern, LikePattern.EscapeCharacter)));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        var page = await users.ToPagedResultAsync(query, sortField, query.SortOrder, Project, cancellationToken);

        return new PagedResult<UserResponse>
        {
            Items = await CompleteAsync(page.Items, today, cancellationToken),
            Page = page.Page,
            PageSize = page.PageSize,
            TotalItems = page.TotalItems
        };
    }

    public async Task<UserResponse?> GetAsync(Guid id, DateOnly today, CancellationToken cancellationToken = default)
    {
        var row = await Project(context.Users.Where(u => u.Id == id)).FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : (await CompleteAsync([row], today, cancellationToken))[0];
    }

    public async Task<Dictionary<Guid, List<UserTenantOrganizationResponse>>> GetTenantOrganizationsAsync(
        IReadOnlyCollection<Guid> userIds,
        DateOnly today,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var rows = await context.LeaseTenants
            .IgnoreQueryFilters()
            .Where(t => userIds.Contains(t.UserId)
                && t.DeletedAt == null
                && t.Lease!.DeletedAt == null
                && t.Lease.Organization!.DeletedAt == null
                && t.Lease.Status != LeaseStatus.Draft)
            .GroupBy(t => new { t.UserId, t.Lease!.OrganizationId, OrganizationName = t.Lease.Organization!.Name })
            .Select(g => new
            {
                g.Key.UserId,
                g.Key.OrganizationId,
                g.Key.OrganizationName,
                HasActiveLease = g.Max(t =>
                    t.Lease!.Status == LeaseStatus.Active
                    && (t.JoinedDate ?? t.Lease.StartDate) <= today
                    && (t.LeftDate == null || t.LeftDate >= today) ? 1 : 0) == 1
            })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.UserId)
            .ToDictionary(
                g => g.Key,
                g => g
                    .OrderBy(r => r.OrganizationName)
                    .Select(r => new UserTenantOrganizationResponse
                    {
                        OrganizationId = r.OrganizationId,
                        OrganizationName = r.OrganizationName,
                        HasActiveLease = r.HasActiveLease
                    })
                    .ToList());
    }

    private static string? PhoneSearchPattern(string term)
    {
        if (!PhoneNumber.IsValid(term))
        {
            return null;
        }

        var normalized = PhoneNumber.Normalize(term)!;
        return normalized.TrimStart('+').Length >= MinPhoneSearchDigits ? LikePattern.Contains(normalized) : null;
    }

    private IQueryable<UserRow> Project(IQueryable<User> users) =>
        users
            .LeftJoin(
                context.MediaAssets.Where(m => m.EntityType == MediaAssetEntityType.UserAvatar),
                u => (Guid?)u.Id,
                m => m.EntityId,
                (u, m) => new { User = u, Media = m })
            .Select(x => new UserRow
            {
                Response = new UserResponse
                {
                    Id = x.User.Id,
                    Email = x.User.Email,
                    EmailVerifiedAt = x.User.EmailVerifiedAt,
                    AwaitingEmailVerification = x.User.EmailVerificationRequired && x.User.EmailVerifiedAt == null,
                    Phone = x.User.Phone,
                    FullName = x.User.FullName,
                    LastLoginAt = x.User.LastLoginAt,
                    IsActive = x.User.IsActive,
                    CreatedAt = x.User.CreatedAt,
                    UpdatedAt = x.User.UpdatedAt,
                    PlatformRole = x.User.UserRoles
                        .Select(ur => ur.Role!)
                        .OrderByDescending(r => r.Slug == RoleSlugs.PlatformAdmin)
                        .ThenBy(r => r.Slug)
                        .Select(r => new RoleResponse
                        {
                            Id = r.Id,
                            Name = r.Name,
                            Slug = r.Slug,
                            Description = r.Description,
                            IsActive = r.IsActive
                        })
                        .FirstOrDefault(),
                    Organizations = x.User.OrganizationMembers
                        .OrderBy(m => m.Organization!.Name)
                        .Select(m => new UserOrganizationResponse
                        {
                            OrganizationId = m.OrganizationId,
                            OrganizationName = m.Organization!.Name,
                            RoleId = m.RoleId,
                            RoleSlug = m.Role!.Slug,
                            RoleName = m.Role.Name
                        })
                        .ToList()
                },
                StorageKey = x.Media == null ? null : x.Media.StorageKey,
                MimeType = x.Media == null ? null : x.Media.MimeType
            });

    private async Task<List<UserResponse>> CompleteAsync(
        IReadOnlyCollection<UserRow> rows, DateOnly today, CancellationToken cancellationToken)
    {
        var tenantOrganizations = await GetTenantOrganizationsAsync(
            rows.Select(x => x.Response.Id).ToList(), today, cancellationToken);

        return rows
            .Select(x => x.Response with
            {
                AvatarUrl = x.StorageKey is null ? null : storageProvider.GetUrl(x.StorageKey, x.MimeType!),
                TenantOrganizations = tenantOrganizations.GetValueOrDefault(x.Response.Id, [])
            })
            .ToList();
    }

    private sealed class UserRow
    {
        public required UserResponse Response { get; init; }
        public string? StorageKey { get; init; }
        public string? MimeType { get; init; }
    }
}
