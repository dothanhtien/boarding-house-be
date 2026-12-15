using FluentValidation;
using BoardingHouse.Application.Common;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Application.DTOs.UtilityReadings;

public class RecordRoomUtilityReadingsRequestValidator : AbstractValidator<RecordRoomUtilityReadingsRequest>
{
    private static readonly DateOnly MinReadOn = new(1, 2, 1);

    public RecordRoomUtilityReadingsRequestValidator()
    {
        RuleFor(x => x.Type).IsInEnum().WithMessage("Type must be periodic, moveIn or moveOut");

        RuleFor(x => x.ReadOn)
            .LessThanOrEqualTo(_ => DateOnly.FromDateTime(DateTime.UtcNow))
            .WithMessage("ReadOn must not be in the future")
            .GreaterThanOrEqualTo(MinReadOn)
            .WithMessage($"ReadOn must not be before {MinReadOn:yyyy-MM-dd}");

        RuleFor(x => x.ReadingMonth)
            .NotNull().WithMessage("ReadingMonth is required")
            .Must(month => BillingMonth.IsFirstDay(month!.Value)).WithMessage("ReadingMonth must be the first day of a month")
            .LessThanOrEqualTo(_ => BillingMonth.Of(DateOnly.FromDateTime(DateTime.UtcNow)).AddMonths(1).FirstDay)
            .WithMessage("ReadingMonth must not be later than next month")
            .When(x => x.Type == UtilityReadingType.Periodic);

        RuleFor(x => x.ReadingMonth)
            .Null().WithMessage("ReadingMonth is only for a periodic reading")
            .When(x => x.Type != UtilityReadingType.Periodic);

        RuleFor(x => x.LeaseId)
            .NotNull().WithMessage("LeaseId is required for a move-out reading")
            .When(x => x.Type == UtilityReadingType.MoveOut);

        RuleFor(x => x.LeaseId)
            .Null().WithMessage("LeaseId is only for a move-out reading")
            .When(x => x.Type != UtilityReadingType.MoveOut);

        RuleFor(x => x.ReadOn)
            .Must((x, readOn) => BillingMonth.Of(readOn ?? DateOnly.FromDateTime(DateTime.UtcNow))
                .MonthsUntil(BillingMonth.Of(x.ReadingMonth!.Value)) is 0 or 1)
            .WithMessage("ReadOn must fall within ReadingMonth or the month before it")
            .When(x => x.ReadingMonth is { } month && BillingMonth.IsFirstDay(month));

        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Items must not be empty")
            .Must(items => items.Count <= RecordRoomUtilityReadingsRequest.MaxItems)
            .WithMessage($"At most {RecordRoomUtilityReadingsRequest.MaxItems} readings can be recorded per request")
            .Must(items => items.Where(i => i is not null).Select(i => i.ServiceId).AllUnique())
            .WithMessage("Each utility service can only appear once");

        RuleForEach(x => x.Items)
            .NotNull().WithMessage("Item must not be null")
            .SetValidator(new RecordRoomUtilityReadingItemRequestValidator());
    }
}
