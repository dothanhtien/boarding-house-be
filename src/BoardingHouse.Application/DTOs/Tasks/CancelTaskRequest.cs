namespace BoardingHouse.Application.DTOs.Tasks;

public record CancelTaskRequest
{
    public string Reason { get; init; } = null!;
}
