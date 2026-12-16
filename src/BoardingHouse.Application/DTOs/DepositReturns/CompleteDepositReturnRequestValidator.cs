using FluentValidation;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.DTOs.DepositReturns;

public class CompleteDepositReturnRequestValidator : AbstractValidator<CompleteDepositReturnRequest>
{
    public CompleteDepositReturnRequestValidator()
    {
        RuleFor(x => x.ReturnedAmount)
            .NotNull().WithMessage("ReturnedAmount is required");

        RuleFor(x => x.Method)
            .Must(method => method is PaymentMethod.Cash or PaymentMethod.BankTransfer)
            .WithMessage(DepositReturn.MethodMessage)
            .When(x => x.Method is not null);

        RuleFor(x => x.ReturnedAt)
            .NotNull().WithMessage("ReturnedAt is required")
            .Must(date => date <= DateTimeOffset.UtcNow + Payment.MaxClockSkew)
            .WithMessage(DepositReturn.ReturnedAtInFutureMessage);

        RuleFor(x => x.TransactionReference)
            .Must(reference => reference!.Trim().Length <= Payment.TransactionReferenceMaxLength)
            .WithMessage($"TransactionReference must not exceed {Payment.TransactionReferenceMaxLength} characters")
            .When(x => x.TransactionReference is not null);
    }
}
