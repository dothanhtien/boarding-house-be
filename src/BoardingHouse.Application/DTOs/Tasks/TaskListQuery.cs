using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.DTOs.Tasks;

public record TaskListQuery : PageRequest
{
    public Guid? OrganizationId { get; init; }
    public Guid? PropertyId { get; init; }
    public string? Kind { get; init; }
    // Null = OPEN + IN_PROGRESS
    public TaskItemStatus? Status { get; init; }
    public Guid? AssigneeId { get; init; }
    public bool AssignedToMe { get; init; }
    public bool IncludeSnoozed { get; init; }
    public string? Search { get; init; }
    public string? SortBy { get; init; }
    public SortOrder SortOrder { get; init; } = SortOrder.Asc;
}
