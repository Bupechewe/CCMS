namespace ComplaintManagement.Api.Documentation;

/// <summary>The body of every error response, as written by ApiError. Used for documentation only.</summary>
public sealed record ApiProblem(string Type, string Title, int Status, string Code, string? Message,
    Dictionary<string, string[]>? Errors, string ErrorReference);

/// <summary>Marks a create endpoint that honours the Idempotency-Key header.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AcceptsIdempotencyKeyAttribute : Attribute;
