using System.Security.Claims;
using ComplaintManagement.Domain.Entities;

namespace ComplaintManagement.Application.Common;

/// <summary>
/// The parts of an HTTP request a service may need, without the web framework: who is calling,
/// which credentials were sent, and the response headers the service wants set.
/// </summary>
public sealed class RequestContext
{
    public required ClaimsPrincipal User { get; init; }
    /// <summary>The signed-in account the session check already loaded, or null for anonymous callers.</summary>
    public User? AccountUser { get; init; }
    public string GuestAccessToken { get; init; } = string.Empty;
    public bool HasAuthorizationHeader { get; init; }
    /// <summary>The Idempotency-Key header, or null when the caller sent none.</summary>
    public string? IdempotencyKey { get; init; }
    /// <summary>Where the request came from, for the audit record.</summary>
    public string? IpAddress { get; init; }
    public string? CorrelationId { get; init; }
    public IDictionary<string, string> ResponseHeaders { get; } = new Dictionary<string, string>();

    public void NoStore() => ResponseHeaders["Cache-Control"] = "private, no-store";
}
