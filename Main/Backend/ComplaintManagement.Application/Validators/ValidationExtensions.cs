using FluentValidation;

namespace ComplaintManagement.Application.Validators;

/// <summary>
/// Services call validators explicitly, after their access checks, so the order of responses stays under
/// their control. Business rules that need the database stay in the services.
/// </summary>
public static class ValidationExtensions
{
    public static Dictionary<string, string[]> Check<T>(this IValidator<T> validator, T request) =>
        validator.Validate(request).Errors
            .GroupBy(failure => failure.PropertyName)
            .ToDictionary(group => group.Key, group => group.Select(failure => failure.ErrorMessage).ToArray());

    // The rules below keep the wording the API has always used.
    internal static IRuleBuilderOptions<T, string> RequiredText<T>(this IRuleBuilderInitial<T, string> rule, string name) =>
        rule.Cascade(CascadeMode.Stop).NotEmpty().WithMessage($"The {name} field is required.");

    internal static IRuleBuilderOptions<T, TProperty> AtMost<T, TProperty>(
        this IRuleBuilder<T, TProperty> rule, string name, int maximum) where TProperty : class? =>
        rule.Must(value => value is not string text || text.Length <= maximum)
            .WithMessage($"The field {name} must be a string with a maximum length of {maximum}.");

    internal static IRuleBuilderOptions<T, string> LengthBetween<T>(
        this IRuleBuilder<T, string> rule, string name, int minimum, int maximum) =>
        rule.Length(minimum, maximum).WithMessage(
            $"The field {name} must be a string with a minimum length of {minimum} and a maximum length of {maximum}.");

    internal static IRuleBuilderOptions<T, string> Email<T>(this IRuleBuilder<T, string> rule, string name) =>
        rule.EmailAddress().WithMessage($"The {name} field is not a valid e-mail address.");
}
