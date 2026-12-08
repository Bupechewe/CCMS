using ComplaintManagement.Application.DTOs;
using FluentValidation;

namespace ComplaintManagement.Application.Validators;

public sealed class AdminActionRequestValidator : AbstractValidator<AdminActionRequest>
{
    public static readonly AdminActionRequestValidator Instance = new();

    public AdminActionRequestValidator() =>
        RuleFor(r => r.Reason).RequiredText("Reason").AtMost("Reason", 500);
}

public sealed class AddPlatformAdminRequestValidator : AbstractValidator<AddPlatformAdminRequest>
{
    public static readonly AddPlatformAdminRequestValidator Instance = new();

    public AddPlatformAdminRequestValidator()
    {
        Include(AdminActionRequestValidator.Instance);
        RuleFor(r => r.FullName).RequiredText("FullName").AtMost("FullName", 200);
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
    }
}
