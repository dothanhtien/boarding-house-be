using FluentValidation.TestHelper;
using BoardingHouse.Application.DTOs.Organizations;

namespace BoardingHouse.UnitTests.DTOs;

public class OrganizationMemberLookupQueryValidatorTests
{
    private readonly OrganizationMemberLookupQueryValidator _validator = new();

    [Theory]
    [InlineData("0912345678", null)]
    [InlineData(null, "member@test.com")]
    public void Validate_ExactlyOneValidValue_HasNoErrors(string? phone, string? email)
    {
        var result = _validator.TestValidate(new OrganizationMemberLookupQuery { Phone = phone, Email = email });

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("0912345678", "member@test.com")]
    [InlineData("abc", null)]
    [InlineData(null, "not-an-email")]
    public void Validate_InvalidQuery_HasErrors(string? phone, string? email)
    {
        var result = _validator.TestValidate(new OrganizationMemberLookupQuery { Phone = phone, Email = email });

        Assert.False(result.IsValid);
    }
}
