using FluentValidation;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;

namespace BoardingHouse.Application.DTOs.Auth;

public class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty().WithMessage("Token is required")
            .Matches($"^[A-Za-z0-9_-]{{{VerificationTokens.Length}}}$").WithMessage(PasswordResetService.InvalidLinkMessage);

        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Password is required")
            .MinimumLength(8).WithMessage("Password must be at least 8 characters")
            .MaximumLength(72).WithMessage("Password exceeds 72 characters");

        RuleFor(x => x.PasswordConfirmation)
            .NotEmpty().WithMessage("Password confirmation is required")
            .Equal(x => x.Password).WithMessage("Password confirmation does not match password");
    }
}
