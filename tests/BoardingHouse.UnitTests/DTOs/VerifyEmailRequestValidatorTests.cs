using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;

namespace BoardingHouse.UnitTests.DTOs;

public class VerifyEmailRequestValidatorTests
{
    private readonly VerifyEmailRequestValidator _validator = new();

    [Fact]
    public void GeneratedToken_IsValid() =>
        Assert.True(_validator.Validate(new VerifyEmailRequest { Token = VerificationTokens.Generate().Token }).IsValid);

    [Theory]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void MalformedToken_GetsTheSameMessageAsAnUnknownOne(string token)
    {
        var result = _validator.Validate(new VerifyEmailRequest { Token = token });

        Assert.Equal(EmailVerificationService.InvalidLinkMessage, Assert.Single(result.Errors).ErrorMessage);
    }
}
