namespace BoardingHouse.Domain.Common;

public interface IUpdateAuditable
{
    DateTimeOffset? UpdatedAt { get; }
    Guid? UpdatedBy { get; }
}
