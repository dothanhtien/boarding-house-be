using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Domain.Properties;

public class Property : BaseEntity, IAggregateRoot
{
    public Guid OrganizationId { get; private set; }
    public Organization? Organization { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public string? Province { get; private set; }
    public string? District { get; private set; }
    public string? Ward { get; private set; }
    public string? Address { get; private set; }
    public bool IsActive { get; private set; } = true;
    public int? DefaultBillingDay { get; private set; }
    private LateFeeType? _lateFeeType;
    private decimal? _lateFeeValue;
    private int? _lateFeeGraceDays;

    public LateFeePolicy LateFee
    {
        get => new(_lateFeeType, _lateFeeValue, _lateFeeGraceDays);
        private set => (_lateFeeType, _lateFeeValue, _lateFeeGraceDays) = (value.Type, value.Value, value.GraceDays);
    }

    public PropertyDetails Details =>
        new(Name, Description, Province, District, Ward, Address, IsActive, DefaultBillingDay, LateFee);

    private Property() { }

    public static Property Create(Guid organizationId, PropertyDetails details, Guid createdBy)
    {
        var property = new Property { OrganizationId = organizationId, CreatedBy = createdBy };
        property.Update(details);
        return property;
    }

    public void Update(PropertyDetails details)
    {
        if (string.IsNullOrWhiteSpace(details.Name))
        {
            throw new DomainException("Name is required");
        }

        BillingDayRule.EnsureValid(details.DefaultBillingDay, nameof(DefaultBillingDay));

        Name = details.Name;
        Description = details.Description;
        Province = details.Province;
        District = details.District;
        Ward = details.Ward;
        Address = details.Address;
        IsActive = details.IsActive;
        DefaultBillingDay = details.DefaultBillingDay;
        LateFee = details.LateFee;
    }
}
