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
            .LessThanOrEqualTo(DashboardRevenueQuery.LatestMonth)
            .WithMessage($"To must be {DashboardRevenueQuery.LatestMonth:yyyy-MM-dd} or earlier")
            .When(x => x.To is not null);

        RuleFor(x => x.To)
            .GreaterThanOrEqualTo(DashboardRevenueQuery.EarliestToWithoutFrom)
            .WithMessage($"To must be {DashboardRevenueQuery.EarliestToWithoutFrom:yyyy-MM-dd} or later when From is omitted")
            .When(x => x.To is not null && x.From is null);
    }
}
