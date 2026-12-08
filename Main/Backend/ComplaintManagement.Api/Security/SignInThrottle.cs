using System.Threading.RateLimiting;
using ComplaintManagement.Application.Security;

namespace ComplaintManagement.Api.Security;

/// <summary>
/// Sign-in attempts per identifier per minute, whether or not an account has that identifier. This is burst
/// control, not a lockout: the account lockout is Identity's own.
/// </summary>
public sealed class SignInThrottle : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(
        identifier => RateLimitPartition.GetFixedWindowLimiter(identifier, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = AccountSecurityRules.SignInPerIdentifier,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));

    public bool TryAcquire(string identifier)
    {
        using var lease = _limiter.AttemptAcquire(identifier.Trim().ToUpperInvariant());
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
