using FluentValidation;

namespace BoardingHouse.Application.DTOs.Organizations
{
    public class AddOrganizationMemberRequestValidator : AbstractValidator<AddOrganizationMemberRequest>
    {
        public AddOrganizationMemberRequestValidator()
        {
            RuleFor(x => x.UserId).NotEmpty().WithMessage("UserId is required");
            RuleFor(x => x.RoleId).NotEqual(Guid.Empty).WithMessage("RoleId must not be empty when sent");
        }
    }
}
