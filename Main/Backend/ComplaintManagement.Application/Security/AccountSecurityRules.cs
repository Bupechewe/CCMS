namespace ComplaintManagement.Application.Security;

/// <summary>The account security numbers, in one place so that code, messages and tests agree.</summary>
public static class AccountSecurityRules
{
    public const int MinimumPasswordLength = 8;
    public const int MaximumPasswordLength = 128;

    public const int MaximumFailedSignIns = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    public const int CodeLength = 6;
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(20);
    public const int CodeAttempts = 5;
    public static readonly TimeSpan CodeResendWait = TimeSpan.FromSeconds(60);

    public const int BackupCodeCount = 10;

    // Requests per minute.
    public const int SignInPerAddress = 60;
    public const int SignInPerIdentifier = 10;
    public const int CodeRequestsPerAddress = 10;
    public const int SearchPerUser = 60;
    public const int AdminEmailsPerAdmin = 6;
    public const int ExportsPerUser = 20;
    /// <summary>Session refreshes. Generous, because an office shares one address.</summary>
    public const int RefreshPerAddress = 120;
}
