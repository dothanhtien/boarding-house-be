using FluentValidation;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.DTOs.DepositReturns;

public class CreateDepositReturnRequestValidator : AbstractValidator<CreateDepositReturnRequest>
{
    public CreateDepositReturnRequestValidator()
    {
        RuleFor(x => x.DeductionAmount)
            .GreaterThanOrEqualTo(0).WithMessage(DepositReturn.DeductionNegativeMessage)
            .PrecisionScale(18, 2, ignoreTrailingZeros: true).WithMessage(Payment.AmountPrecisionMessage);

        RuleFor(x => x.DeductionReason)
            .NotEmpty().WithMessage(DepositReturn.DeductionReasonRequiredMessage)
            .When(x => x.DeductionAmount > 0);

        RuleFor(x => x.DeductionReason)
            .Must(reason => reason!.Trim().Length <= DepositReturn.DeductionReasonMaxLength)
            .WithMessage(DepositReturn.DeductionReasonTooLongMessage)
            .When(x => x.DeductionReason is not null);

        RuleFor(x => x.Note)
            .MaximumLength(DepositReturn.NoteMaxLength).WithMessage(DepositReturn.NoteTooLongMessage);
    }
}
