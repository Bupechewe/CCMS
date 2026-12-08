using System.Globalization;
using System.Security.Claims;

namespace ComplaintManagement.Api.Security;

/// <summary>Marks the endpoints an account may call while it still has terms to accept.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowBeforeTermsAcceptanceAttribute : Attribute;

internal static class TermsRequirement
{
    /// <summary>When the person signed in, carried by the access token through every renewal.</summary>
    internal const string SignedInAtClaim = "signed_in_at";

    internal static Claim ToClaim(DateTime signedInAt) => new(SignedInAtClaim,
        new DateTimeOffset(DateTime.SpecifyKind(signedInAt, DateTimeKind.Utc))
            .ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));

    internal static DateTime? SignedInAt(ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue(SignedInAtClaim), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? DateTimeOffset.FromUnixTimeMilliseconds(value).UtcDateTime
            : null;
}
