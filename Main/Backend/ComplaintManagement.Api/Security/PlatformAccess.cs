using ComplaintManagement.Api.Errors;
using ComplaintManagement.Application.Security;

namespace ComplaintManagement.Api.Security;

/// <summary>
/// Marks the few endpoints a platform administration account may call. Everything unmarked is refused to such
/// an account, so a new endpoint that shows organization or complaint data is closed to it from the start.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowPlatformAccountAttribute : Attribute;

/// <summary>Marks the endpoints an account may call while it still has to change its password.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowBeforePasswordChangeAttribute : Attribute;

internal static class PlatformAccess
{
    /// <summary>The authorization policy of the platform administration endpoints.</summary>
    public const string Policy = PlatformRoles.Admin;

    /// <summary>Added on each request from the database; never carried in the token.</summary>
    public const string Claim = "platform_admin";
}

/// <summary>Applies the two account restrictions. Runs after authentication, once routing has chosen an endpoint.</summary>
internal static class AccountRestrictions
{
    internal static async Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        var endpoint = http.GetEndpoint();
        if (endpoint is not null && AccountSession.FindUser(http) is { } user)
        {
            if (user.IsPlatformAccount && endpoint.Metadata.GetMetadata<AllowPlatformAccountAttribute>() is null)
            {
                await new ApiError(403, "platform_account_restricted",
                    "Platform administration accounts cannot open organization or complaint information.")
                    .ExecuteAsync(http);
                return;
            }

            if (user.MustChangePassword && endpoint.Metadata.GetMetadata<AllowBeforePasswordChangeAttribute>() is null)
            {
                await new ApiError(403, "password_change_required", "Change your password before continuing.")
                    .ExecuteAsync(http);
                return;
            }
        }

        await next(http);
    }
}
