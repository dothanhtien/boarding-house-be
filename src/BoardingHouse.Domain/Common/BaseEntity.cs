namespace BoardingHouse.Domain.Common;

public abstract class BaseEntity : AuditableEntity, ISoftDeletable
{
    public DateTimeOffset? DeletedAt { get; protected set; }
    public Guid? DeletedBy { get; protected set; }

    public bool IsDeleted => DeletedAt.HasValue;
}
