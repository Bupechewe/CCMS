using ComplaintManagement.Application.DTOs;
using FluentValidation;

namespace ComplaintManagement.Application.Validators;

public sealed class DeleteAccountRequestValidator : AbstractValidator<DeleteAccountRequest>
{
    public static readonly DeleteAccountRequestValidator Instance = new();

    public DeleteAccountRequestValidator() =>
        RuleFor(r => r.CurrentPassword).RequiredText("CurrentPassword").AtMost("CurrentPassword", 256);
}

public sealed class CancelDeletionRequestValidator : AbstractValidator<CancelDeletionRequest>
{
    public static readonly CancelDeletionRequestValidator Instance = new();

    public CancelDeletionRequestValidator()
    {
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
        RuleFor(r => r.Password).RequiredText("Password").AtMost("Password", 256);
    }
}
