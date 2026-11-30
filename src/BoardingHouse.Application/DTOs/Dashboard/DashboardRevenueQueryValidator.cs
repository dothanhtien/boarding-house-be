using FluentValidation;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.DTOs.Dashboard;

public class DashboardRevenueQueryValidator : AbstractValidator<DashboardRevenueQuery>
{
    public DashboardRevenueQueryValidator()
    {
        RuleFor(x => x.From)
            .Must(month => BillingMonth.IsFirstDay(month!.Value)).WithMessage("From must be the first day of a month")
            .When(x => x.From is not null);

        RuleFor(x => x.To)
            .Must(month => BillingMonth.IsFirstDay(month!.Value)).WithMessage("To must be the first day of a month")
            .When(x => x.To is not null);
    }
}
