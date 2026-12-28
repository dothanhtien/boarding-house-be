namespace BoardingHouse.Domain.Common;

public interface ISoftDeletable
{
    DateTimeOffset? DeletedAt { get; }
    Guid? DeletedBy { get; }
    bool IsDeleted { get; }
}
