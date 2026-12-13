using System.Linq.Expressions;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Mappings;

// One profile mapping for both sides: ITenantQueries projects with it, a service maps the profile it just loaded or saved
public static class TenantResponseMappings
{
    public static readonly Expression<Func<TenantProfile, TenantProfileResponse>> ProfileProjection = p => new TenantProfileResponse
    {
        Id = p.Id,
        UserId = p.UserId,
        IdentityType = p.IdentityType,
        IdentityNumber = p.IdentityNumber,
        IdentityIssuedDate = p.IdentityIssuedDate,
        IdentityIssuedPlace = p.IdentityIssuedPlace,
        IdentityExpiryDate = p.IdentityExpiryDate,
        DateOfBirth = p.DateOfBirth,
        Gender = p.Gender,
        PermanentAddress = p.PermanentAddress,
        EmergencyContactName = p.EmergencyContactName,
        EmergencyContactPhone = p.EmergencyContactPhone,
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt
    };

    private static readonly Func<TenantProfile, TenantProfileResponse> MapProfile = ProfileProjection.Compile();

    public static TenantProfileResponse ToResponse(this TenantProfile profile) => MapProfile(profile);

    public static TenantResponse ToNewTenantResponse(this User user, TenantProfileResponse? profile) => new()
    {
        Id = user.Id,
        FullName = user.FullName,
        Phone = user.Phone,
        Email = user.Email,
        IsActive = user.IsActive,
        CreatedAt = user.CreatedAt,
        Profile = profile
    };
}
