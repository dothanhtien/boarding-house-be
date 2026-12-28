using BoardingHouse.Api.DTOs.Media;
using BoardingHouse.Application.Services.Storage;
using FluentValidation;

namespace BoardingHouse.Api.DTOs.UtilityReadings;

public class RecognizeUtilityReadingRequestValidator : AbstractValidator<RecognizeUtilityReadingRequest>
{
    public RecognizeUtilityReadingRequestValidator()
    {
        RuleFor(x => x.ServiceId)
            .NotEmpty().WithMessage("ServiceId is required");

        RuleFor(x => x.File)
            .NotNull().WithMessage("File is required")
            .ValidMediaFile(MediaLimits.AllowedImageMimeTypes);

        RuleFor(x => x.FrameX)
            .NotNull().WithMessage("FrameX is required")
            .GreaterThanOrEqualTo(0).WithMessage("FrameX must not be negative");

        RuleFor(x => x.FrameY)
            .NotNull().WithMessage("FrameY is required")
            .GreaterThanOrEqualTo(0).WithMessage("FrameY must not be negative");

        RuleFor(x => x.FrameWidth)
            .NotNull().WithMessage("FrameWidth is required")
            .GreaterThan(0).WithMessage("FrameWidth must be greater than 0");

        RuleFor(x => x.FrameHeight)
            .NotNull().WithMessage("FrameHeight is required")
            .GreaterThan(0).WithMessage("FrameHeight must be greater than 0");
    }
}
