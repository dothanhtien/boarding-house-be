namespace BoardingHouse.Application.DTOs.Tasks;

public record TaskDetailResponse : TaskResponse
{
    public required List<TaskStatusHistoryResponse> StatusHistories { get; init; }
}
