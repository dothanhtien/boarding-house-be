using System.Linq.Expressions;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Mappings;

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

    public static readonly Expression<Func<User, TenantResponse>> Projection = u => new TenantResponse
    {
        Id = u.Id,
        FullName = u.FullName,
        Phone = u.Phone,
        Email = u.Email,
        EmailVerified = u.EmailVerifiedAt != null,
        IsActive = u.IsActive,
        CreatedAt = u.CreatedAt
    };

    private static readonly Func<User, TenantResponse> Map = Projection.Compile();

    public static TenantResponse ToNewTenantResponse(this User user, TenantProfileResponse? profile) =>
        Map(user) with { Profile = profile };
}
