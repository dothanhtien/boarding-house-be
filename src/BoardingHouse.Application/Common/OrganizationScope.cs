using BoardingHouse.Application.Exceptions;

namespace BoardingHouse.Application.Common;

public class OrganizationScope
{
    public required bool IsUnrestricted { get; init; }

    public required IReadOnlySet<Guid> OrganizationIds { get; init; }

    public IReadOnlySet<Guid> MemberOrganizationIds { get; init; } = new HashSet<Guid>();

    public bool Allows(Guid organizationId) => IsUnrestricted || OrganizationIds.Contains(organizationId);

    public void EnsureAllows(Guid organizationId, string? notFoundMessage = null)
    {
        if (Allows(organizationId)) return;

        if (MemberOrganizationIds.Contains(organizationId))
        {
            throw new AppForbiddenException("You do not have permission to perform this action in this organization");
        }

        throw new AppNotFoundException(notFoundMessage ?? NotFoundMessages.Organization(organizationId));
    }

    public static readonly OrganizationScope None = new()
    {
        IsUnrestricted = false,
        OrganizationIds = new HashSet<Guid>()
    };
}
