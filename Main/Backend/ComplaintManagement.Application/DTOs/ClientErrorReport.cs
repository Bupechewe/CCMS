using System.Text.Json.Serialization;

namespace ComplaintManagement.Application.DTOs;

/// <summary>A frontend error. Only these four values are accepted; anything else is refused.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ClientErrorReport(string? Message, string? Route, string? Build, string? CorrelationId);
