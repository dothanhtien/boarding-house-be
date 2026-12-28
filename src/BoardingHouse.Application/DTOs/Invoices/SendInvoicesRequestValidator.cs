using FluentValidation;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.DTOs.Invoices;

public class SendInvoicesRequestValidator : AbstractValidator<SendInvoicesRequest>
{
    public SendInvoicesRequestValidator()
    {
        RuleFor(x => x.BillingMonth)
            .NotNull().WithMessage("BillingMonth is required")
            .Must(month => BillingMonth.IsFirstDay(month!.Value)).WithMessage("BillingMonth must be the first day of a month");
    }
}
