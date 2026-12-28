using FluentValidation;

namespace BoardingHouse.Application.DTOs.Users;

public class UpdateMyProfileRequestValidator : AbstractValidator<UpdateMyProfileRequest>
{
    public UpdateMyProfileRequestValidator()
    {
        RuleFor(x => x.FullName.Value)
            .NotEmpty().WithMessage("Full name is required")
            .MaximumLength(255).WithMessage("Full name exceeds 255 characters")
            .When(x => x.FullName.IsSet)
            .OverridePropertyName("FullName");
    }
}
