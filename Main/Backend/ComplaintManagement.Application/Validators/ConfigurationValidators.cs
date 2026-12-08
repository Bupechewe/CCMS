using System.Text.RegularExpressions;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Services.Complaints;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using ComplaintManagement.Domain.Entities;
using FluentValidation;

namespace ComplaintManagement.Application.Validators;

// Field rules for organization settings and complaint changes. Values are judged as they will be stored
// (trimmed, codes upper-cased). Rules that compare items or need the database stay in the services.

internal static partial class ConfigurationText
{
    internal static bool Name(string? value) => value?.Trim().Length is >= 1 and <= 150;
    internal static bool Code(string? value) => CodePattern().IsMatch(value?.Trim().ToUpperInvariant() ?? "");
    internal static bool Description(string? value) => (value?.Trim().Length ?? 0) <= 1000;

    [GeneratedRegex(@"\A[A-Z0-9][A-Z0-9_-]{0,49}\z")]
    private static partial Regex CodePattern();
}

public sealed class CategoryRequestValidator : AbstractValidator<CategoryRequest>
{
    public static readonly CategoryRequestValidator Instance = new();

    public CategoryRequestValidator()
    {
        RuleFor(r => r.Name).Must(ConfigurationText.Name)
            .WithMessage("Category name must contain 1 to 150 characters.");
        RuleFor(r => r.Code).Must(ConfigurationText.Code)
            .WithMessage("Category code must contain 1 to 50 uppercase letters, numbers, hyphens or underscores.");
        RuleFor(r => r.Description).Must(ConfigurationText.Description)
            .WithMessage("Description cannot exceed 1000 characters.");
    }
}

public sealed class DepartmentRequestValidator : AbstractValidator<DepartmentRequest>
{
    public static readonly DepartmentRequestValidator Instance = new();

    public DepartmentRequestValidator()
    {
        RuleFor(r => r.Name).Must(ConfigurationText.Name)
            .WithMessage("Department name must contain 1 to 150 characters.");
        RuleFor(r => r.Code).Must(ConfigurationText.Code)
            .WithMessage("Department code must contain 1 to 50 uppercase letters, numbers, hyphens or underscores.");
        RuleFor(r => r.Description).Must(ConfigurationText.Description)
            .WithMessage("Description cannot exceed 1000 characters.");
    }
}

public sealed class ProfileRequestValidator : AbstractValidator<ProfileRequest>
{
    public static readonly ProfileRequestValidator Instance = new();

    public ProfileRequestValidator()
    {
        // Website and contact email are checked with the rules shared with organization creation.
        RuleFor(r => r.Name).Must(v => v?.Trim().Length is >= 2 and <= 200)
            .WithMessage("Name must contain 2 to 200 characters.");
    }
}

public sealed class PriorityOptionRequestValidator : AbstractValidator<PriorityOptionRequest>
{
    public static readonly PriorityOptionRequestValidator Instance = new();

    public PriorityOptionRequestValidator()
    {
        RuleFor(r => r.Label).Must(v => v?.Trim().Length is >= 1 and <= 50)
            .WithMessage("Each priority needs a unique name of up to 50 characters.");
        RuleFor(r => r.Description).Must(v => (v?.Trim().Length ?? 0) <= 250)
            .WithMessage("Priority descriptions must contain 250 characters or fewer.");
        RuleFor(r => r.DisplayOrder).Must(v => v >= 1 && v <= ComplaintPriority.Levels.Count)
            .WithMessage("Use each display position from 1 to 4 once.");
        RuleFor(r => r.IsActive).NotNull()
            .WithMessage("Set the active state for each priority. Normal is the intake default and must stay active.");
    }
}

public sealed class UpdateComplaintAssignmentRequestValidator : AbstractValidator<UpdateComplaintAssignmentRequest>
{
    public static readonly UpdateComplaintAssignmentRequestValidator Instance = new();

    public UpdateComplaintAssignmentRequestValidator()
    {
        RuleFor(r => r.Reason).Must(v => v is null || v.Length <= 500)
            .WithMessage("Assignment reason cannot exceed 500 characters.");
    }
}

public sealed class UpdateComplaintStatusRequestValidator : AbstractValidator<UpdateComplaintStatusRequest>
{
    public static readonly UpdateComplaintStatusRequestValidator Instance = new();

    public UpdateComplaintStatusRequestValidator()
    {
        RuleFor(r => r.TargetStateId).Must(v => v is null or > 0).WithMessage("Choose a valid target state.");
        RuleFor(r => r.Status).Must(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length <= 100)
            .When(r => r.TargetStateId is null).WithMessage("Choose a target state.");
        RuleFor(r => r.Reason).Must(v => v is null || v.Length <= 500)
            .WithMessage("The reason cannot exceed 500 characters.");
        RuleFor(r => r.ResolutionSummary).Must(v => v is null || v.Length <= 4000)
            .WithMessage("The resolution summary cannot exceed 4000 characters.");
    }
}

public sealed class UpdateComplaintPriorityRequestValidator : AbstractValidator<UpdateComplaintPriorityRequest>
{
    public static readonly UpdateComplaintPriorityRequestValidator Instance = new();

    public UpdateComplaintPriorityRequestValidator()
    {
        RuleFor(r => r.Priority).Must(v => ComplaintPriority.TryNormalize(v, out _))
            .WithMessage("Select a valid priority.");
        RuleFor(r => r.Reason).Must(v => v is null || v.Length <= 500)
            .WithMessage("Keep the reason within 500 characters.");
    }
}

public sealed class UpdateWorkflowStateLifecycleStageRequestValidator
    : AbstractValidator<UpdateWorkflowStateLifecycleStageRequest>
{
    public static readonly UpdateWorkflowStateLifecycleStageRequestValidator Instance = new();

    public UpdateWorkflowStateLifecycleStageRequestValidator()
    {
        RuleFor(r => r.LifecycleStage)
            .Must(v => v?.Trim().ToLowerInvariant() is "active" or "resolved" or "closed")
            .WithMessage("Lifecycle stage must be Active, Resolved, or Closed.");
    }
}
