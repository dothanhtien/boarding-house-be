namespace BoardingHouse.Domain.Tasks;

public sealed record TaskSystemDetails(
    string Kind,
    string SourceKey,
    Guid? PropertyId,
    Guid? RoomId,
    string Title,
    TaskPriority Priority,
    DateOnly? DueDate,
    string EntityType,
    Guid EntityId,
    IReadOnlyDictionary<string, string> Metadata);
