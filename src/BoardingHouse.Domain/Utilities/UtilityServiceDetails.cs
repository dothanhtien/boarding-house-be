
namespace BoardingHouse.Domain.Utilities;

public sealed record UtilityServiceDetails(
    string Name,
    UtilityBillingMethod BillingMethod,
    string Unit,
    decimal DefaultUnitPrice,
    bool IsActive);
