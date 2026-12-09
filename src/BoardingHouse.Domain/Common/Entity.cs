namespace BoardingHouse.Domain.Common;

public abstract class Entity
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public Guid Id { get; protected set; } = Guid.NewGuid();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public IReadOnlyList<IDomainEvent> PullDomainEvents()
    {
        var events = _domainEvents.ToList();
        _domainEvents.Clear();
        return events;
    }

    // No == / != overloads: EF translates entity comparisons in LINQ itself, and an operator overload would change that
    public override bool Equals(object? obj) =>
        obj is Entity other && (ReferenceEquals(this, other) || (GetType() == other.GetType() && Id == other.Id));

    public override int GetHashCode() => Id.GetHashCode();
}
