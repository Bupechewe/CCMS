using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using FluentValidation;

namespace ComplaintManagement.Application.Validators;

public sealed class CreateOrganizationRequestValidator : AbstractValidator<CreateOrganizationRequest>
{
    public static readonly CreateOrganizationRequestValidator Instance = new();

    public CreateOrganizationRequestValidator()
    {
        RuleFor(r => r.Name).RequiredText("Name").LengthBetween("Name", 2, 200);
        RuleFor(r => r.Slug).RequiredText("Slug").LengthBetween("Slug", 2, 100);
    }
}

public sealed class CreateOrganizationInvitationRequestValidator : AbstractValidator<CreateOrganizationInvitationRequest>
{
    public static readonly CreateOrganizationInvitationRequestValidator Instance = new();

    public CreateOrganizationInvitationRequestValidator()
    {
        RuleFor(r => r.Email).RequiredText("Email").Email("Email").AtMost("Email", 320);
        RuleFor(r => r.Role).RequiredText("Role").AtMost("Role", 50);
    }
}

public sealed class AcceptOrganizationInvitationRequestValidator : AbstractValidator<AcceptOrganizationInvitationRequest>
{
    public static readonly AcceptOrganizationInvitationRequestValidator Instance = new();

    public AcceptOrganizationInvitationRequestValidator() =>
        RuleFor(r => r.Token).RequiredText("Token").AtMost("Token", 200);
}

public sealed class UpdateOrganizationMembershipRoleRequestValidator
    : AbstractValidator<UpdateOrganizationMembershipRoleRequest>
{
    public static readonly UpdateOrganizationMembershipRoleRequestValidator Instance = new();

    public UpdateOrganizationMembershipRoleRequestValidator() =>
        RuleFor(r => r.Role).RequiredText("Role").AtMost("Role", 50);
}

public sealed class TransferOrganizationOwnershipRequestValidator
    : AbstractValidator<TransferOrganizationOwnershipRequest>
{
    public static readonly TransferOrganizationOwnershipRequestValidator Instance = new();

    public TransferOrganizationOwnershipRequestValidator() =>
        RuleFor(r => r.TargetMembershipId).GreaterThanOrEqualTo(1)
            .WithMessage($"The field TargetMembershipId must be between 1 and {int.MaxValue}.");
}

public sealed class UpdateSlaPolicyRequestValidator : AbstractValidator<UpdateSlaPolicyRequest>
{
    public const int MaximumTargetMinutes = 525600;
    public static readonly UpdateSlaPolicyRequestValidator Instance = new();

    public UpdateSlaPolicyRequestValidator()
    {
        RuleFor(r => r.ResponseTargetMinutes).InclusiveBetween(1, MaximumTargetMinutes)
            .WithMessage("Response target must be 1–525600 minutes.");
        RuleFor(r => r.ResolutionTargetMinutes)
            .Must((request, resolution) => resolution >= request.ResponseTargetMinutes && resolution <= MaximumTargetMinutes)
            .WithMessage("Resolution target must be at least the response target and no more than 525600 minutes.");
    }
}

public sealed class UpdateComplaintSubmissionSettingsRequestValidator
    : AbstractValidator<UpdateComplaintSubmissionSettingsRequest>
{
    public static readonly UpdateComplaintSubmissionSettingsRequestValidator Instance = new();

    public UpdateComplaintSubmissionSettingsRequestValidator()
    {
        RuleFor(r => r.AllowRegisteredSubmissions).NotNull().WithMessage("This setting must be supplied.");
        RuleFor(r => r.AllowGuestSubmissions).NotNull().WithMessage("This setting must be supplied.");
        RuleFor(r => r.AnonymousRetentionDays).Must(days => days is null or (>= 1 and <= 3650))
            .WithMessage("Anonymous retention must be between 1 and 3650 days.");
    }
}
