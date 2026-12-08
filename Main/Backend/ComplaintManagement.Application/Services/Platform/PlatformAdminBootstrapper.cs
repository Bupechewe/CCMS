using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Application.Services.Platform;

public enum BootstrapOutcome { AlreadyPresent, Created, Skipped }

/// <summary>
/// Creates the first platform administrator from settings when there is none, on a new or an existing
/// database. It only ever creates a new account: an existing one is never turned into an administrator.
/// </summary>
public sealed class PlatformAdminBootstrapper(
    IApplicationDbContext db, UserManager<User> users, IAccountAudit audit,
    IOptions<PlatformAdminOptions> options, ILogger<PlatformAdminBootstrapper> logger)
{
    public async Task<BootstrapOutcome> RunAsync(CancellationToken ct)
    {
        if (await PlatformAdminAccounts.Active(db).AnyAsync(ct)) return BootstrapOutcome.AlreadyPresent;

        var settings = options.Value;
        var email = settings.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(settings.Password))
            return Skip("PlatformAdmin:Email and PlatformAdmin:Password are not both set");
        if (email.Length > 320 || !System.Net.Mail.MailAddress.TryCreate(email, out var address) || address.Address != email)
            return Skip("PlatformAdmin:Email is not a valid email address");
        if (await users.FindByEmailAsync(email) is not null || await users.FindByNameAsync(email) is not null)
            return Skip("an account already uses the PlatformAdmin:Email address, and existing accounts are never promoted");
        if (!await AccountEntry.MeetsPasswordPolicyAsync(users, new User(), settings.Password))
            return Skip("PlatformAdmin:Password does not meet the password rules");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = new User
        {
            UserName = email,
            Email = email,
            FullName = string.IsNullOrWhiteSpace(settings.FullName) ? "Platform Administrator" : settings.FullName.Trim(),
            EmailConfirmed = true,
            IsActive = true,
            IsPlatformAccount = true,
            MustChangePassword = true
        };
        if (!(await users.CreateAsync(user, settings.Password)).Succeeded)
            return Skip("the account could not be created");

        await PlatformAdminAccounts.GrantAsync(db, user.Id, ct);
        audit.Add(AccountAuditEventTypes.PlatformAdminCreated, user.Id, null, details: "Created at start-up from settings");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogWarning("The first platform administrator account {UserId} was created. Its password must be changed at first sign-in.", user.Id);
        return BootstrapOutcome.Created;
    }

    private BootstrapOutcome Skip(string reason)
    {
        logger.LogWarning("There is no active platform administrator and none was created: {Reason}.", reason);
        return BootstrapOutcome.Skipped;
    }
}
