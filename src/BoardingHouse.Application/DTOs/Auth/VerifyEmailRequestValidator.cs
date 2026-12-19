using FluentValidation;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;

namespace BoardingHouse.Application.DTOs.Auth;

public class VerifyEmailRequestValidator : AbstractValidator<VerifyEmailRequest>
{
    public VerifyEmailRequestValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty().WithMessage("Token is required")
            .Matches($"^[A-Za-z0-9_-]{{{VerificationTokens.Length}}}$").WithMessage(EmailVerificationService.InvalidLinkMessage);
    }
}
