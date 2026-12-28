using FluentValidation;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.DTOs.Tasks;

public class CancelTaskRequestValidator : AbstractValidator<CancelTaskRequest>
{
    public CancelTaskRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage(TaskItem.CancelReasonRequiredMessage)
            .MaximumLength(TaskItem.CancelReasonMaxLength).WithMessage(TaskItem.CancelReasonTooLongMessage);
    }
}
