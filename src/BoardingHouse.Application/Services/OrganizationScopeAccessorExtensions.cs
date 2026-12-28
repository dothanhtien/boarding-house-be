using BoardingHouse.Application.Common;

namespace BoardingHouse.Application.Services;

public static class OrganizationScopeAccessorExtensions
{
    public static async Task<OrganizationScope> EnsureScopeAsync(
        this IOrganizationScopeAccessor organizationScopeAccessor,
        Guid organizationId,
        string resource,
        string action,
        string? notFoundMessage = null,
        CancellationToken cancellationToken = default)
    {
        var scope = await organizationScopeAccessor.GetScopeAsync(resource, action, cancellationToken);
        scope.EnsureAllows(organizationId, notFoundMessage);
        return scope;
    }
}
