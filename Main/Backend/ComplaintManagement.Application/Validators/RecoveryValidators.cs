using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Security;
using FluentValidation;

namespace ComplaintManagement.Application.Validators;

public sealed class CreateBackupCodesRequestValidator : AbstractValidator<CreateBackupCodesRequest>
{
    public static readonly CreateBackupCodesRequestValidator Instance = new();

    public CreateBackupCodesRequestValidator() =>
        RuleFor(r => r.CurrentPassword).RequiredText("CurrentPassword").AtMost("CurrentPassword", 256);
}

public sealed class RecoverStartRequestValidator : AbstractValidator<RecoverStartRequest>
{
    public static readonly RecoverStartRequestValidator Instance = new();

    public RecoverStartRequestValidator()
    {
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
        RuleFor(r => r.BackupCode).RequiredText("BackupCode").AtMost("BackupCode", 40);
        RuleFor(r => r.NewEmail).RequiredText("NewEmail").Email("NewEmail").AtMost("NewEmail", 320);
    }
}

public sealed class RecoverCompleteRequestValidator : AbstractValidator<RecoverCompleteRequest>
{
    public static readonly RecoverCompleteRequestValidator Instance = new();

    public RecoverCompleteRequestValidator()
    {
        Include(RecoverStartRequestValidator.Instance);
        RuleFor(r => r.EmailCode).RequiredText("EmailCode").AtMost("EmailCode", 20);
        RuleFor(r => r.NewPassword).RequiredText("NewPassword").LengthBetween("NewPassword",
            AccountSecurityRules.MinimumPasswordLength, AccountSecurityRules.MaximumPasswordLength);
        RuleFor(r => r.ConfirmPassword).RequiredText("ConfirmPassword")
            .Equal(r => r.NewPassword).WithMessage("'ConfirmPassword' and 'NewPassword' do not match.");
    }
}
