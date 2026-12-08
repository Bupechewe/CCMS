using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Security;
using FluentValidation;

namespace ComplaintManagement.Application.Validators;

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public static readonly RegisterRequestValidator Instance = new();

    public RegisterRequestValidator()
    {
        RuleFor(r => r.FullName).RequiredText("FullName").AtMost("FullName", 200);
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
        RuleFor(r => r.Password).RequiredText("Password").LengthBetween("Password",
            AccountSecurityRules.MinimumPasswordLength, AccountSecurityRules.MaximumPasswordLength);
        RuleFor(r => r.ConfirmPassword).RequiredText("ConfirmPassword")
            .Equal(r => r.Password).WithMessage("'ConfirmPassword' and 'Password' do not match.");
        RuleFor(r => r.ContinueTo).AtMost("ContinueTo", 200);
        RuleFor(r => r.InvitationToken).AtMost("InvitationToken", 200);
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public static readonly LoginRequestValidator Instance = new();

    public LoginRequestValidator()
    {
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
        RuleFor(r => r.Password).RequiredText("Password").AtMost("Password", 128);
    }
}

public sealed class ConfirmEmailRequestValidator : AbstractValidator<ConfirmEmailRequest>
{
    public static readonly ConfirmEmailRequestValidator Instance = new();

    public ConfirmEmailRequestValidator()
    {
        RuleFor(r => r.UserId).RequiredText("UserId");
        RuleFor(r => r.Token).RequiredText("Token");
    }
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public static readonly ForgotPasswordRequestValidator Instance = new();

    public ForgotPasswordRequestValidator() =>
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
}

public sealed class ResendVerificationRequestValidator : AbstractValidator<ResendVerificationRequest>
{
    public static readonly ResendVerificationRequestValidator Instance = new();

    public ResendVerificationRequestValidator() =>
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public static readonly ResetPasswordRequestValidator Instance = new();

    public ResetPasswordRequestValidator()
    {
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
        RuleFor(r => r.Code).RequiredText("Code").AtMost("Code", 20);
        RuleFor(r => r.NewPassword).RequiredText("NewPassword").LengthBetween("NewPassword",
            AccountSecurityRules.MinimumPasswordLength, AccountSecurityRules.MaximumPasswordLength);
        RuleFor(r => r.ConfirmPassword).RequiredText("ConfirmPassword")
            .Equal(r => r.NewPassword).WithMessage("'ConfirmPassword' and 'NewPassword' do not match.");
    }
}

public sealed class UpdateProfileValidator : AbstractValidator<UpdateProfile>
{
    public static readonly UpdateProfileValidator Instance = new();

    public UpdateProfileValidator() =>
        RuleFor(r => r.FullName).Must(v => ComplaintTextRules.IsPresentWithin(v, 200))
            .OverridePropertyName("fullName").WithMessage("Enter a name containing 1–200 characters.");
}

public sealed class ChangePasswordValidator : AbstractValidator<ChangePassword>
{
    private const string Message = "Current and new passwords are required and can contain at most 256 characters.";
    public static readonly ChangePasswordValidator Instance = new();

    public ChangePasswordValidator() =>
        RuleFor(r => r).Must(r => !string.IsNullOrEmpty(r.CurrentPassword) && r.CurrentPassword.Length <= 256 &&
                !string.IsNullOrEmpty(r.NewPassword) && r.NewPassword.Length <= 256)
            .OverridePropertyName("password").WithMessage(Message);
}
