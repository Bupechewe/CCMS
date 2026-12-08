using Microsoft.AspNetCore.Identity;

namespace ComplaintManagement.Domain.Entities;

public class User : IdentityUser<int>
{
    public string FullName { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public bool IsActive { get; set; } = true;

    /// <summary>Set while a platform administrator has suspended the account. A suspended account is also inactive.</summary>
    public DateTime? SuspendedAt { get; set; }

    /// <summary>
    /// Set once, for accounts created to administer the platform, and never cleared. Such an account cannot
    /// own or join organizations. Whether it may administer right now is decided by the PlatformAdmin role.
    /// </summary>
    public bool IsPlatformAccount { get; set; }

    /// <summary>The account may do nothing else until its password has been changed.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>Set when the holder asked for deletion. The account is inactive from then on and can be
    /// brought back only during the grace period.</summary>
    public DateTime? DeletionRequestedAt { get; set; }

    /// <summary>Set once the person's details have been erased. The row stays so that records still point
    /// somewhere.</summary>
    public DateTime? AnonymizedAt { get; set; }
}