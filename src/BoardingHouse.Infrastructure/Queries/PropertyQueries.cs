using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Properties;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class PropertyQueries(AppDbContext context) : IPropertyQueries
{
    private static readonly Dictionary<string, Expression<Func<Property, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = p => p.Name,
        ["name"] = p => p.Name,
        ["createdAt"] = p => p.CreatedAt,
        ["isActive"] = p => p.IsActive
    };

    // Property.LateFee is built from three private fields (see LateFeePolicyMapping): read the columns
    private static readonly Expression<Func<Property, PropertyResponse>> ToPropertyResponse = p => new PropertyResponse
    {
        Id = p.Id,
        OrganizationId = p.OrganizationId,
        Name = p.Name,
        Description = p.Description,
        Province = p.Province,
        District = p.District,
        Ward = p.Ward,
        Address = p.Address,
        IsActive = p.IsActive,
        DefaultBillingDay = p.DefaultBillingDay,
        LateFeeType = EF.Property<LateFeeType?>(p, "_lateFeeType"),
        LateFeeValue = EF.Property<decimal?>(p, "_lateFeeValue"),
        LateFeeGraceDays = EF.Property<int?>(p, "_lateFeeGraceDays"),
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt
    };

    public Task<PagedResult<PropertyResponse>> SearchAsync(
        PropertyListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default)
    {
        var properties = context.Properties.AsQueryable();

        if (organizationId is not null)
        {
            properties = properties.Where(p => p.OrganizationId == organizationId);
        }
        else if (allowedOrganizationIds is not null)
        {
            properties = properties.Where(p => allowedOrganizationIds.Contains(p.OrganizationId));
        }

        if (query.IsActive is not null)
        {
            properties = properties.Where(p => p.IsActive == query.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            properties = properties.Where(p => EF.Functions.ILike(p.Name, pattern, LikePattern.EscapeCharacter));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        return properties.ToPagedResultAsync(
            query, sortField, query.SortOrder, page => page.Select(ToPropertyResponse), cancellationToken);
    }

    public Task<PropertyResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.Properties
            .Where(p => p.Id == id)
            .Select(ToPropertyResponse)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<PropertyLookupResponse>> LookupActiveAsync(Guid organizationId, CancellationToken cancellationToken = default) =>
        context.Properties
            .Where(p => p.OrganizationId == organizationId && p.IsActive)
            .OrderBy(p => p.Name)
            .Select(p => new PropertyLookupResponse { Id = p.Id, Name = p.Name })
            .ToListAsync(cancellationToken);
}
