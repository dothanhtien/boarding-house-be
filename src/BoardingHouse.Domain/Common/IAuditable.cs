namespace BoardingHouse.Domain.Common;

public interface IAuditable : IUpdateAuditable
{
    DateTimeOffset CreatedAt { get; }
    Guid CreatedBy { get; }
}
