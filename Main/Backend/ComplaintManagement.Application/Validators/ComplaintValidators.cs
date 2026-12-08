using ComplaintManagement.Application.DTOs;
using FluentValidation;

namespace ComplaintManagement.Application.Validators;

internal static class ComplaintTextRules
{
    internal static bool IsPresentWithin(string? value, int maximum) =>
        value?.Trim() is { Length: > 0 } text && text.Length <= maximum;
}

public sealed class CreateComplaintRequestValidator : AbstractValidator<CreateComplaintRequest>
{
    public static readonly CreateComplaintRequestValidator Instance = new();

    public CreateComplaintRequestValidator()
    {
        RuleFor(r => r.Subject).Must(v => ComplaintTextRules.IsPresentWithin(v, 200))
            .WithMessage("Enter a subject of 1–200 characters.");
        RuleFor(r => r.Description).Must(v => ComplaintTextRules.IsPresentWithin(v, 5000))
            .WithMessage("Enter a description of 1–5000 characters.");
    }
}

public sealed class CreatePublicComplaintRequestValidator : AbstractValidator<CreatePublicComplaintRequest>
{
    public static readonly CreatePublicComplaintRequestValidator Instance = new();

    public CreatePublicComplaintRequestValidator()
    {
        RuleFor(r => r.Subject).Must(v => ComplaintTextRules.IsPresentWithin(v, 200))
            .WithMessage("Enter a subject of 1–200 characters.");
        RuleFor(r => r.Description).Must(v => ComplaintTextRules.IsPresentWithin(v, 5000))
            .WithMessage("Enter a description of 1–5000 characters.");
    }
}

public sealed class CreateComplaintMessageRequestValidator : AbstractValidator<CreateComplaintMessageRequest>
{
    public static readonly CreateComplaintMessageRequestValidator Instance = new();

    public CreateComplaintMessageRequestValidator() =>
        RuleFor(r => r.Body).Must(v => ComplaintTextRules.IsPresentWithin(v, 5000))
            .WithMessage("Message body must contain 1–5000 characters.");
}
