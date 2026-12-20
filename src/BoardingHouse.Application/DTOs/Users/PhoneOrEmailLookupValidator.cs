using FluentValidation;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.DTOs.Users;

public abstract class PhoneOrEmailLookupValidator<T> : AbstractValidator<T> where T : IPhoneOrEmailLookup
{
    protected PhoneOrEmailLookupValidator()
    {
        RuleFor(x => x)
            .Must(x => string.IsNullOrWhiteSpace(x.Phone) != string.IsNullOrWhiteSpace(x.Email))
            .WithMessage("Send exactly one of phone or email")
            .OverridePropertyName(nameof(IPhoneOrEmailLookup.Phone));

        RuleFor(x => x.Phone)
            .Must(PhoneNumber.IsValid).WithMessage("Phone is invalid")
            .When(x => !string.IsNullOrWhiteSpace(x.Phone));

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("Email is invalid")
            .MaximumLength(255).WithMessage("Email exceeds 255 characters")
            .When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}
