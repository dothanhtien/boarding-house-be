using FluentValidation;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.DTOs.Tasks;

public class CreateTaskRequestValidator : AbstractValidator<CreateTaskRequest>
{
    public CreateTaskRequestValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage(TaskItem.TitleRequiredMessage)
            .MaximumLength(TaskItem.TitleMaxLength);

        RuleFor(x => x.Description).MaximumLength(TaskItem.DescriptionMaxLength);

        RuleFor(x => x.PropertyId)
            .NotNull().WithMessage(TaskItem.RoomWithoutPropertyMessage)
            .When(x => x.RoomId is not null);

        RuleFor(x => x.Priority).IsInEnum();
    }
}
