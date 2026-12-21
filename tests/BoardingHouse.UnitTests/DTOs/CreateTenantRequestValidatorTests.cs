using BoardingHouse.Domain.Identity;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;

namespace BoardingHouse.UnitTests.DTOs;

public class CreateTenantRequestValidatorTests
{
    private readonly CreateTenantRequestValidator _validator = new();

    private static CreateTenantRequest Valid() => new()
    {
        FullName = "Nguyen Van A",
        Phone = "0912345678",
        Password = "password123",
        PasswordConfirmation = "password123"
    };

    [Fact]
    public void Validate_PhoneOnly_IsValid()
    {
        var result = _validator.Validate(Valid());

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_FormattedPhoneAndEmail_IsValid()
    {
        var result = _validator.Validate(Valid() with { Phone = "+84 912.345.678", Email = "tenant@test.com" });

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmailOnly_IsValid(string? phone)
    {
        var result = _validator.Validate(Valid() with { Phone = phone, Email = "tenant@test.com" });

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "  ")]
    public void Validate_NeitherPhoneNorEmail_HasSinglePhoneError(string? phone, string? email)
    {
        var result = _validator.Validate(Valid() with { Phone = phone, Email = email });

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(CreateTenantRequest.Phone), error.PropertyName);
        Assert.Equal("Phone or email is required", error.ErrorMessage);
    }

    [Fact]
    public void Validate_InvalidPhone_HasPhoneError()
    {
        var result = _validator.Validate(Valid() with { Phone = "09abc45678", Email = "tenant@test.com" });

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(CreateTenantRequest.Phone), error.PropertyName);
        Assert.Equal("Phone is invalid", error.ErrorMessage);
    }

    [Fact]
    public void Validate_InvalidEmail_HasEmailError()
    {
        var result = _validator.Validate(Valid() with { Email = "not-an-email" });

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateTenantRequest.Email));
    }

    [Fact]
    public void Validate_PasswordConfirmationMismatch_HasError()
    {
        var result = _validator.Validate(Valid() with { PasswordConfirmation = "different123" });

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateTenantRequest.PasswordConfirmation));
    }

    [Fact]
    public void Validate_InvalidProfile_HasNestedProfileError()
    {
        var result = _validator.Validate(Valid() with
        {
            Profile = new UpdateTenantProfileRequest
            {
                IdentityType = IdentityType.CitizenIdentityCard,
                IdentityNumber = "123"
            }
        });

        Assert.Contains(result.Errors, e => e.PropertyName == "Profile.IdentityNumber");
    }
}
