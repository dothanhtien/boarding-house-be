using System.Linq.Expressions;
using BoardingHouse.Application.DTOs.UtilityServices;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Application.Mappings;

// One mapping for both sides: IUtilityQueries projects with it, a service maps the aggregate it just loaded or saved
public static class UtilityServiceResponseMappings
{
    public static readonly Expression<Func<UtilityService, UtilityServiceResponse>> Projection = s => new UtilityServiceResponse
    {
        Id = s.Id,
        PropertyId = s.PropertyId,
        Name = s.Name,
        Type = s.Type,
        BillingMethod = s.BillingMethod,
        Unit = s.Unit,
        DefaultUnitPrice = s.DefaultUnitPrice,
        IsActive = s.IsActive,
        CreatedAt = s.CreatedAt,
        UpdatedAt = s.UpdatedAt
    };

    private static readonly Func<UtilityService, UtilityServiceResponse> Map = Projection.Compile();

    public static UtilityServiceResponse ToResponse(this UtilityService service) => Map(service);
}
