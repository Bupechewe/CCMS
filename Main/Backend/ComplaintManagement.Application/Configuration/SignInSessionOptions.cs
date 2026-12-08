namespace ComplaintManagement.Application.Configuration;

/// <summary>How long a browser stays signed in. The access token itself lasts 30 minutes.</summary>
public sealed class SignInSessionOptions
{
    /// <summary>A browser left unused for this long has to sign in again. Each refresh starts the time anew.</summary>
    public int RefreshTokenDays { get; set; } = 7;

    /// <summary>However often it is refreshed, a sign-in ends after this long.</summary>
    public int AbsoluteDays { get; set; } = 30;

    /// <summary>How often expired sessions and codes are deleted; 0 turns the job off.</summary>
    public int CleanupIntervalMinutes { get; set; } = 60;
}
