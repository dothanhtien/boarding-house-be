using FluentValidation;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.DTOs.Tasks;

public class UpdateTaskRequestValidator : AbstractValidator<UpdateTaskRequest>
{
    public UpdateTaskRequestValidator()
    {
        RuleFor(x => x.Title.Value)
            .NotEmpty().WithMessage(TaskItem.TitleRequiredMessage)
            .MaximumLength(TaskItem.TitleMaxLength).WithMessage(TaskItem.TitleTooLongMessage)
            .When(x => x.Title.IsSet)
            .OverridePropertyName("Title");

        RuleFor(x => x.Description.Value)
            .MaximumLength(TaskItem.DescriptionMaxLength).WithMessage(TaskItem.DescriptionTooLongMessage)
            .When(x => x.Description is { IsSet: true, Value: not null })
            .OverridePropertyName("Description");

        RuleFor(x => x.Priority.Value)
            .NotNull().WithMessage("Priority must not be null")
            .IsInEnum()
            .When(x => x.Priority.IsSet)
            .OverridePropertyName("Priority");
    }
}
