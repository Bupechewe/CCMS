namespace ComplaintManagement.Application.Common;

/// <summary>What a service call ended with. The API layer maps each outcome to one HTTP response.</summary>
public enum ServiceOutcome
{
    Ok, Created, Accepted, NoContent, BadRequest, Unauthorized, Forbidden, NotFound,
    Conflict, ValidationProblem, Problem, StatusCode, Json, File
}

/// <summary>
/// The result of a service operation. It carries no web types: the API layer turns it into a response
/// and keeps the same status codes and JSON bodies the controllers returned before.
/// </summary>
public sealed class ServiceResult
{
    public ServiceOutcome Outcome { get; init; }
    public object? Value { get; init; }
    public string? Location { get; init; }
    public IDictionary<string, string[]>? Errors { get; init; }
    public string? Title { get; init; }
    public string? Detail { get; init; }
    public int? StatusCode { get; init; }
    public Stream? FileStream { get; init; }
    public string? ContentType { get; init; }
    public string? FileName { get; init; }
}

/// <summary>Factory methods named like the web framework's result helpers, so moved code reads the same.</summary>
public static class ServiceResults
{
    public static ServiceResult Ok() => new() { Outcome = ServiceOutcome.Ok };
    public static ServiceResult Ok(object? value) => new() { Outcome = ServiceOutcome.Ok, Value = value };
    public static ServiceResult Created(string location, object? value) =>
        new() { Outcome = ServiceOutcome.Created, Location = location, Value = value };
    public static ServiceResult Accepted() => new() { Outcome = ServiceOutcome.Accepted };
    public static ServiceResult Accepted(string location, object? value) =>
        new() { Outcome = ServiceOutcome.Accepted, Location = location, Value = value };
    public static ServiceResult NoContent() => new() { Outcome = ServiceOutcome.NoContent };
    public static ServiceResult BadRequest() => new() { Outcome = ServiceOutcome.BadRequest };
    public static ServiceResult BadRequest(object? value) => new() { Outcome = ServiceOutcome.BadRequest, Value = value };
    public static ServiceResult Unauthorized() => new() { Outcome = ServiceOutcome.Unauthorized };
    public static ServiceResult Forbid() => new() { Outcome = ServiceOutcome.Forbidden };
    public static ServiceResult NotFound() => new() { Outcome = ServiceOutcome.NotFound };
    public static ServiceResult NotFound(object? value) => new() { Outcome = ServiceOutcome.NotFound, Value = value };
    public static ServiceResult Conflict() => new() { Outcome = ServiceOutcome.Conflict };
    public static ServiceResult Conflict(object? value) => new() { Outcome = ServiceOutcome.Conflict, Value = value };
    public static ServiceResult ValidationProblem(IDictionary<string, string[]> errors) =>
        new() { Outcome = ServiceOutcome.ValidationProblem, Errors = errors };
    public static ServiceResult Problem(string? detail = null, string? title = null, int? statusCode = null) =>
        new() { Outcome = ServiceOutcome.Problem, Detail = detail, Title = title, StatusCode = statusCode };
    public static ServiceResult StatusCode(int statusCode) =>
        new() { Outcome = ServiceOutcome.StatusCode, StatusCode = statusCode };
    public static ServiceResult Json(object? value, int? statusCode = null) =>
        new() { Outcome = ServiceOutcome.Json, Value = value, StatusCode = statusCode };
    public static ServiceResult File(Stream stream, string contentType, string fileName) =>
        new() { Outcome = ServiceOutcome.File, FileStream = stream, ContentType = contentType, FileName = fileName };
}
