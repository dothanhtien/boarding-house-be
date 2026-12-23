using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;

namespace BoardingHouse.UnitTests.DTOs;

public class ResetPasswordRequestValidatorTests
{
    private readonly ResetPasswordRequestValidator _validator = new();

    private static ResetPasswordRequest Valid() => new()
    {
        Token = VerificationTokens.Generate().Token,
        Password = "new-password",
        PasswordConfirmation = "new-password"
    };

    [Fact]
    public void Validate_ValidRequest_IsValid() => Assert.True(_validator.Validate(Valid()).IsValid);

    [Theory]
    [InlineData("too-short")]
    [InlineData("not base64url, but forty-three characters!!")]
    public void Validate_MalformedToken_SaysTheLinkIsInvalid(string token)
    {
        var result = _validator.Validate(Valid() with { Token = token });

        Assert.Contains(result.Errors, e => e.ErrorMessage == PasswordResetService.InvalidLinkMessage);
    }

    [Fact]
    public void Validate_ShortPassword_FailsOnPassword()
    {
        var result = _validator.Validate(Valid() with { Password = "short", PasswordConfirmation = "short" });

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ResetPasswordRequest.Password));
    }

    [Fact]
    public void Validate_ConfirmationMismatch_FailsOnConfirmation()
    {
        var result = _validator.Validate(Valid() with { PasswordConfirmation = "something-else" });

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ResetPasswordRequest.PasswordConfirmation));
    }
}
