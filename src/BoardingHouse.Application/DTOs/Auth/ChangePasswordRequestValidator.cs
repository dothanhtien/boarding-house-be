using FluentValidation;

namespace BoardingHouse.Application.DTOs.Auth;

public class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword)
            .NotEmpty().WithMessage("Current password is required");

        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("New password is required")
            .MinimumLength(8).WithMessage("New password must be at least 8 characters")
            .MaximumLength(72).WithMessage("New password exceeds 72 characters")
            .NotEqual(x => x.CurrentPassword).WithMessage("New password must differ from the current password");

        RuleFor(x => x.NewPasswordConfirmation)
            .NotEmpty().WithMessage("Password confirmation is required")
            .Equal(x => x.NewPassword).WithMessage("Password confirmation does not match password");
    }
}
