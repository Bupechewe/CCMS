namespace ComplaintManagement.Application.Exceptions;

/// <summary>
/// An expected failure. The API turns it into the standard error response. The message is shown to the
/// caller, so it must be plain language without internal details or other people's data.
/// </summary>
public abstract class AppException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}

public sealed class NotFoundException(string message, string code = "not_found") : AppException(404, code, message);

public sealed class ForbiddenException(string message, string code = "forbidden") : AppException(403, code, message);

public sealed class ConflictException(string message, string code = "conflict") : AppException(409, code, message);

public sealed class BusinessRuleException(string message, string code = "business_rule") : AppException(400, code, message);

public sealed class RequestValidationException(IDictionary<string, string[]> errors,
    string message = "Check your entries and try again.") : AppException(400, "validation_failed", message)
{
    public IDictionary<string, string[]> Errors { get; } = errors;
}
