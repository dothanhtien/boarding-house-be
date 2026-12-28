using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Domain.Leasing;

public sealed record LeaseUtilityServiceSelection(UtilityService Service, decimal? UnitPriceOverride, int Quantity);
