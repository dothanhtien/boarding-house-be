using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities.Enums;

namespace BoardingHouse.Domain.Entities;

public class LeaseUtilityService : IAuditable
{
    public Guid LeaseId { get; private set; }
    public Lease? Lease { get; private set; }

    public Guid ServiceId { get; private set; }
    public UtilityService? Service { get; private set; }

    public decimal? UnitPriceOverride { get; private set; }
    public int Quantity { get; private set; } = 1;
    public bool IsActive { get; private set; } = true;

    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public decimal EffectiveUnitPrice(UtilityService service) => UnitPriceOverride ?? Of(service).DefaultUnitPrice;

    public bool IsBillable(UtilityService service) => IsActive && Of(service) is { IsActive: true, IsDeleted: false };

    private LeaseUtilityService() { }

    public LeaseUtilityService(
        Guid leaseId, UtilityService service, decimal? unitPriceOverride, int quantity, Guid createdBy)
    {
        LeaseId = leaseId;
        ServiceId = service.Id;
        Service = service;
        CreatedBy = createdBy;
        SetUnitPriceOverride(unitPriceOverride);
        SetQuantity(quantity, service);
    }

    public int BillableQuantity(UtilityService service, int tenantCount) => Of(service).BillingMethod switch
    {
        UtilityBillingMethod.PerTenant => tenantCount,
        UtilityBillingMethod.Fixed => Quantity,
        _ => throw new InvalidOperationException(
            $"Utility service '{service.Name}' is metered: its charge comes from the meter reading")
    };

    public decimal ChargeFor(UtilityService service, int tenantCount) => EffectiveUnitPrice(service) * BillableQuantity(service, tenantCount);

    public void SetUnitPriceOverride(decimal? unitPriceOverride)
    {
        if (unitPriceOverride < 0)
        {
            throw new DomainException("UnitPriceOverride must not be negative");
        }

        UnitPriceOverride = unitPriceOverride;
    }

    public void SetQuantity(int quantity, UtilityService service)
    {
        if (quantity <= 0)
        {
            throw new DomainException("Quantity must be greater than 0");
        }

        if (quantity != 1 && !Of(service).SupportsQuantity)
        {
            throw new DomainException(
                $"Utility service '{service.Name}' is billed {service.BillingMethod} and cannot have a quantity");
        }

        Quantity = quantity;
    }

    public void SetIsActive(bool isActive) => IsActive = isActive;

    private UtilityService Of(UtilityService service) =>
        service.Id == ServiceId
            ? service
            : throw new InvalidOperationException($"Utility service '{service.Id}' is not the one of this row ({ServiceId})");
}
