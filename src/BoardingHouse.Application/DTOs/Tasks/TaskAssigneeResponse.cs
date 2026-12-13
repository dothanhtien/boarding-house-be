namespace BoardingHouse.Application.DTOs.Tasks;

public record TaskAssigneeResponse
{
    public required Guid Id { get; init; }
    public required string FullName { get; init; }
}
