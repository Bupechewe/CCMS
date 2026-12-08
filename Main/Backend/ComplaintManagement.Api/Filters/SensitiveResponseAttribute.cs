namespace ComplaintManagement.Api.Filters;

/// <summary>
/// Marks an endpoint whose response carries a secret (access token, tracking credential, invitation details).
/// Such responses are never compressed: with compression over HTTPS, the size of a body that mixes a secret
/// with attacker-chosen text can leak the secret a character at a time (the BREACH attack).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SensitiveResponseAttribute : Attribute;
