using BoardingHouse.Application.DTOs.Auth;

namespace BoardingHouse.UnitTests.DTOs;

public class ChangePasswordRequestValidatorTests
{
    private readonly ChangePasswordRequestValidator _validator = new();

    private static ChangePasswordRequest Valid() => new()
    {
        CurrentPassword = "password123",
        NewPassword = "new-password",
        NewPasswordConfirmation = "new-password"
    };

    [Fact]
    public void Validate_ValidRequest_IsValid() => Assert.True(_validator.Validate(Valid()).IsValid);

    [Theory]
    [InlineData("short")]
    [InlineData("")]
    public void Validate_NewPasswordTooShort_FailsOnNewPassword(string password)
    {
        var result = _validator.Validate(Valid() with { NewPassword = password, NewPasswordConfirmation = password });

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ChangePasswordRequest.NewPassword));
    }

    [Fact]
    public void Validate_NewPasswordSameAsCurrent_Fails()
    {
        var result = _validator.Validate(Valid() with { NewPassword = "password123", NewPasswordConfirmation = "password123" });

        Assert.Contains(result.Errors, e => e.ErrorMessage == "New password must differ from the current password");
    }

    [Fact]
    public void Validate_ConfirmationMismatch_FailsOnConfirmation()
    {
        var result = _validator.Validate(Valid() with { NewPasswordConfirmation = "something-else" });

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ChangePasswordRequest.NewPasswordConfirmation));
    }
}
