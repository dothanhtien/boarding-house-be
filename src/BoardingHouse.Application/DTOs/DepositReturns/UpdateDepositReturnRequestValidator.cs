using FluentValidation;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.DTOs.DepositReturns;

public class UpdateDepositReturnRequestValidator : AbstractValidator<UpdateDepositReturnRequest>
{
    public UpdateDepositReturnRequestValidator()
    {
        RuleFor(x => x.DeductionAmount.Value)
            .GreaterThanOrEqualTo(0).WithMessage(DepositReturn.DeductionNegativeMessage)
            .PrecisionScale(18, 2, ignoreTrailingZeros: true).WithMessage(Payment.AmountPrecisionMessage)
            .When(x => x.DeductionAmount.IsSet)
            .OverridePropertyName("DeductionAmount");

        RuleFor(x => x.DeductionReason.Value)
            .Must(reason => reason!.Trim().Length <= DepositReturn.DeductionReasonMaxLength)
            .WithMessage(DepositReturn.DeductionReasonTooLongMessage)
            .When(x => x.DeductionReason is { IsSet: true, Value: not null })
            .OverridePropertyName("DeductionReason");

        RuleFor(x => x.Note.Value)
            .MaximumLength(DepositReturn.NoteMaxLength).WithMessage(DepositReturn.NoteTooLongMessage)
            .When(x => x.Note is { IsSet: true, Value: not null })
            .OverridePropertyName("Note");
    }
}
