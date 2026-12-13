using FluentValidation;
using BoardingHouse.Application.Services.Tasks;

namespace BoardingHouse.Application.DTOs.Tasks;

public class TaskListQueryValidator : AbstractValidator<TaskListQuery>
{
    public TaskListQueryValidator()
    {
        RuleFor(x => x.Kind)
            .Must(kind => TaskKindPermissions.SourceResourceByKind.ContainsKey(kind!))
            .WithMessage($"Kind must be one of: {string.Join(", ", TaskKindPermissions.SourceResourceByKind.Keys)}")
            .When(x => x.Kind is not null);

        RuleFor(x => x.Status).IsInEnum();

        RuleFor(x => x.AssigneeId)
            .Null().WithMessage("Use either AssigneeId or AssignedToMe")
            .When(x => x.AssignedToMe);

        RuleFor(x => x.Search).MaximumLength(100);
    }
}
