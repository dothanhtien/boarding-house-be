namespace BoardingHouse.Application.DTOs.Tenants;

public record TenantListItemResponse
{
    public required Guid Id { get; init; }
    public required string FullName { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public required bool IsActive { get; init; }
    public required TenantStayStatus Status { get; init; }

    public IReadOnlyList<TenantStayResponse> Stays { get; init; } = [];
}
