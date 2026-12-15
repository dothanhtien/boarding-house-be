using FluentValidation;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.DTOs.UtilityReadings;

public class UtilityReadingRoomMetersQueryValidator : AbstractValidator<UtilityReadingRoomMetersQuery>
{
    public UtilityReadingRoomMetersQueryValidator()
    {
        RuleFor(x => x.ReadingMonth)
            .Must(month => BillingMonth.IsFirstDay(month!.Value)).WithMessage("ReadingMonth must be the first day of a month")
            .When(x => x.ReadingMonth is not null);
    }
}
