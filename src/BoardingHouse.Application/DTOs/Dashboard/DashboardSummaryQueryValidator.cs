using FluentValidation;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.DTOs.Dashboard;

public class DashboardSummaryQueryValidator : AbstractValidator<DashboardSummaryQuery>
{
    public DashboardSummaryQueryValidator()
    {
        RuleFor(x => x.Month)
            .Must(month => BillingMonth.IsFirstDay(month!.Value)).WithMessage("Month must be the first day of a month")
            .LessThanOrEqualTo(DashboardSummaryQuery.LatestMonth)
            .WithMessage($"Month must be {DashboardSummaryQuery.LatestMonth:yyyy-MM-dd} or earlier")
            .When(x => x.Month is not null);

        RuleFor(x => x.ExpiringWithinDays)
            .InclusiveBetween(1, DashboardSummaryQuery.MaxExpiringWithinDays);
    }
}
