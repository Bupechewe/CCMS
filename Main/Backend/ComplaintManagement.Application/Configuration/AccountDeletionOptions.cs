namespace ComplaintManagement.Application.Configuration;

/// <summary>Account deletion: how long a request can be cancelled, and how often due accounts are anonymized.</summary>
public sealed class AccountDeletionOptions
{
    /// <summary>Days between the request and the anonymization, during which the person can cancel.</summary>
    public int GraceDays { get; set; } = 30;

    /// <summary>How often accounts past that time are anonymized; missing or 0 turns the job off.</summary>
    public int IntervalHours { get; set; }
}
