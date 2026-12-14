namespace BoardingHouse.Application.DTOs.Tasks;

public record TaskSummaryQuery
{
    public Guid? OrganizationId { get; init; }
    public Guid? PropertyId { get; init; }
}
