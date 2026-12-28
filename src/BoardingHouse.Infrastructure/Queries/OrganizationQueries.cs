using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class OrganizationQueries(AppDbContext context) : IOrganizationQueries
{
    private static readonly Dictionary<string, Expression<Func<Organization, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = o => o.Name,
        ["name"] = o => o.Name,
        ["createdAt"] = o => o.CreatedAt,
        ["isActive"] = o => o.IsActive
    };

    private static readonly Dictionary<string, Expression<Func<OrganizationMember, object>>> MemberSortableFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [""] = m => m.CreatedAt,
            ["createdAt"] = m => m.CreatedAt,
            ["userEmail"] = m => m.User!.Email!,
            ["userFullName"] = m => m.User!.FullName,
            ["roleName"] = m => m.Role!.Name
        };

    private static readonly Expression<Func<OrganizationMember, OrganizationMemberResponse>> ToMemberResponse = m =>
        new OrganizationMemberResponse
        {
            Id = m.Id,
            UserId = m.UserId,
            UserEmail = m.User!.Email,
            UserFullName = m.User.FullName,
            RoleId = m.RoleId,
            RoleSlug = m.Role!.Slug,
            RoleName = m.Role.Name,
            CreatedAt = m.CreatedAt
        };

    public Task<PagedResult<OrganizationResponse>> SearchAsync(
        OrganizationListQuery query, CancellationToken cancellationToken = default)
    {
        var organizations = context.Organizations.AsNoTracking();

        if (query.IsActive is not null)
        {
            organizations = organizations.Where(o => o.IsActive == query.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            organizations = organizations.Where(o => EF.Functions.ILike(o.Name, pattern, LikePattern.EscapeCharacter));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        return organizations.ToPagedResultAsync(
            query, sortField, query.SortOrder, page => page.Select(OrganizationResponseMappings.Projection), cancellationToken);
    }

    public async Task<OrganizationResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var organization = await context.Organizations
            .AsNoTracking()
            .Where(o => o.Id == id)
            .Select(OrganizationResponseMappings.Projection)
            .FirstOrDefaultAsync(cancellationToken);

        if (organization is null)
        {
            return null;
        }

        var members = await context.OrganizationMembers
            .AsNoTracking()
            .Where(m => m.OrganizationId == id)
            .OrderBy(m => m.CreatedAt)
            .Select(ToMemberResponse)
            .ToListAsync(cancellationToken);

        return organization with { Members = members };
    }

    // OrganizationSettings.LateFee is built from three private fields (see LateFeePolicyMapping): read the columns
    public Task<OrganizationSettingsResponse?> GetSettingsAsync(Guid organizationId, CancellationToken cancellationToken = default) =>
        context.OrganizationSettings
            .Where(s => s.OrganizationId == organizationId)
            .Select(s => new OrganizationSettingsResponse
            {
                OrganizationId = s.OrganizationId,
                DefaultBillingDay = s.DefaultBillingDay,
                LateFeeType = EF.Property<LateFeeType?>(s, "_lateFeeType"),
                LateFeeValue = EF.Property<decimal?>(s, "_lateFeeValue"),
                LateFeeGraceDays = EF.Property<int?>(s, "_lateFeeGraceDays"),
                VatRate = s.VatRate,
                Currency = s.Currency,
                BankAccountNumber = s.BankAccountNumber,
                BankName = s.BankName,
                BankAccountName = s.BankAccountName,
                BankBin = s.BankBin,
                AutoGenerateInvoices = s.AutoGenerateInvoices,
                AutoSendInvoices = s.AutoSendInvoices,
                InvoiceReminderDaysBefore = s.InvoiceReminderDaysBefore,
                UpdatedAt = s.UpdatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

    public Task<PagedResult<OrganizationMemberResponse>> SearchMembersAsync(
        Guid organizationId, OrganizationMemberListQuery query, CancellationToken cancellationToken = default)
    {
        var members = context.OrganizationMembers
            .AsNoTracking()
            .Where(m => m.OrganizationId == organizationId);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            members = members.Where(m =>
                EF.Functions.ILike(m.User!.Email!, pattern, LikePattern.EscapeCharacter) ||
                EF.Functions.ILike(m.User!.FullName, pattern, LikePattern.EscapeCharacter));
        }

        var sortField = MemberSortableFields.GetValueOrDefault(query.SortBy ?? "", MemberSortableFields[""]);

        return members.ToPagedResultAsync(
            query, sortField, query.SortOrder, page => page.Select(ToMemberResponse), cancellationToken);
    }

    public async Task<OrganizationMemberCandidateResponse?> FindMemberCandidateAsync(
        Guid organizationId, string? phone, string? email, CancellationToken cancellationToken = default)
    {
        var users = context.Users.AsNoTracking();
        users = phone is not null
            ? users.Where(u => u.Phone == phone)
            : users.Where(u => u.Email != null && u.Email.ToLower() == email);

        var candidate = await users
            .Select(u => new
            {
                u.Id,
                u.FullName,
                u.Phone,
                u.Email,
                u.IsActive,
                IsMember = context.OrganizationMembers.Any(m => m.OrganizationId == organizationId && m.UserId == u.Id)
            })
            .FirstOrDefaultAsync(cancellationToken);

        return candidate is null
            ? null
            : new OrganizationMemberCandidateResponse
            {
                Id = candidate.Id,
                FullName = candidate.FullName,
                MaskedPhone = string.IsNullOrEmpty(candidate.Phone) ? null : PhoneNumber.Mask(candidate.Phone),
                MaskedEmail = candidate.Email is null ? null : EmailAddress.Mask(candidate.Email),
                IsActive = candidate.IsActive,
                IsMember = candidate.IsMember
            };
    }
}
