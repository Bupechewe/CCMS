using System.Buffers.Text;
using System.Security.Cryptography;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Application.Validators;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Platform;

/// <summary>
/// The changes platform administrators make. Each one needs a reason and is recorded, in the same
/// transaction, with who made it. None of them returns or sets a password, and none changes an email address.
/// </summary>
public interface IPlatformActionService
{
    Task<ServiceResult> SuspendAccountAsync(RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct);
    Task<ServiceResult> RestoreAccountAsync(RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct);
    Task<ServiceResult> UnlockAccountAsync(RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct);
    Task<ServiceResult> SendPasswordResetAsync(RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct);
    Task<ServiceResult> SuspendOrganizationAsync(RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct);
    Task<ServiceResult> RestoreOrganizationAsync(RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct);
    Task<ServiceResult> AddAdminAsync(RequestContext ctx, int actorId, AddPlatformAdminRequest request, CancellationToken ct);
    Task<ServiceResult> RemoveAdminAsync(RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct);
}

public sealed class PlatformActionService(
    IApplicationDbContext db, UserManager<User> users, IAccountSessions sessions, IAccountAudit audit,
    IPasswordResetService resets, TimeProvider clock) : IPlatformActionService
{
    private const string LastAdminMessage =
        "This is the only active platform administrator. Add another administrator before doing this.";

    public async Task<ServiceResult> SuspendAccountAsync(
        RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct)
    {
        if (Invalid(request) is { } invalid) return invalid;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockPlatformAccountsAsync(ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return ServiceResults.NotFound();
        if (user.SuspendedAt is not null) return Conflict("This account is already suspended.");
        if (!user.IsActive) return Conflict("This account is not active.");
        if (await IsLastActiveAdminAsync(user.Id, ct)) return Conflict(LastAdminMessage, "last_platform_admin");

        user.IsActive = false;
        user.SuspendedAt = clock.GetUtcNow().UtcDateTime;
        // Ends access tokens on their next request; the refresh tokens are revoked below.
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        await sessions.RevokeAllAsync(user.Id, ct);
        audit.Add(AccountAuditEventTypes.AccountSuspended, user.Id, ctx, actorId, reason: request.Reason.Trim());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.NoContent();
    }

    public async Task<ServiceResult> RestoreAccountAsync(
        RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct)
    {
        if (Invalid(request) is { } invalid) return invalid;
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return ServiceResults.NotFound();
        if (user.SuspendedAt is null) return Conflict("This account is not suspended.");

        user.IsActive = true;
        user.SuspendedAt = null;
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        audit.Add(AccountAuditEventTypes.AccountRestored, user.Id, ctx, actorId, reason: request.Reason.Trim());
        await db.SaveChangesAsync(ct);
        return ServiceResults.NoContent();
    }

    public async Task<ServiceResult> UnlockAccountAsync(
        RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct)
    {
        if (Invalid(request) is { } invalid) return invalid;
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return ServiceResults.NotFound();
        if (!(user.LockoutEnd > clock.GetUtcNow())) return Conflict("This account is not locked.");

        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        audit.Add(AccountAuditEventTypes.AccountUnlocked, user.Id, ctx, actorId, reason: request.Reason.Trim());
        await db.SaveChangesAsync(ct);
        return ServiceResults.NoContent();
    }

    public async Task<ServiceResult> SendPasswordResetAsync(
        RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct)
    {
        if (Invalid(request) is { } invalid) return invalid;
        var user = await users.FindByIdAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null) return ServiceResults.NotFound();
        if (!PasswordResetService.MayReset(user))
            return Conflict("A password code can only be sent to an active account with a verified email address.");
        if (!await resets.SendCodeAsync(user, ct))
            return Conflict("No email was sent. A code can be sent once a minute; wait a moment and try again.");

        audit.Add(AccountAuditEventTypes.AdminPasswordResetSent, user.Id, ctx, actorId, reason: request.Reason.Trim());
        await db.SaveChangesAsync(ct);
        return ServiceResults.Json(new { message = "A password code has been emailed to the account holder." }, 202);
    }

    public async Task<ServiceResult> SuspendOrganizationAsync(
        RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct)
    {
        if (Invalid(request) is { } invalid) return invalid;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(id, ct);
        if (organization is null) return ServiceResults.NotFound();
        if (organization.SuspendedAt is not null) return Conflict("This organization is already suspended.");
        if (!organization.IsActive) return Conflict("This organization is not active.");

        organization.IsActive = false;
        organization.SuspendedAt = clock.GetUtcNow().UtcDateTime;
        audit.Add(AccountAuditEventTypes.OrganizationSuspended, null, ctx, actorId, organization.Id, request.Reason.Trim());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.NoContent();
    }

    public async Task<ServiceResult> RestoreOrganizationAsync(
        RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct)
    {
        if (Invalid(request) is { } invalid) return invalid;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(id, ct);
        if (organization is null) return ServiceResults.NotFound();
        if (organization.SuspendedAt is null) return Conflict("This organization is not suspended.");

        organization.IsActive = true;
        organization.SuspendedAt = null;
        audit.Add(AccountAuditEventTypes.OrganizationRestored, null, ctx, actorId, organization.Id, request.Reason.Trim());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.NoContent();
    }

    public async Task<ServiceResult> AddAdminAsync(
        RequestContext ctx, int actorId, AddPlatformAdminRequest request, CancellationToken ct)
    {
        var errors = AddPlatformAdminRequestValidator.Instance.Check(request);
        if (errors.Count > 0) return ServiceResults.ValidationProblem(errors);

        var email = request.Email.Trim();
        User user;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await LockPlatformAccountsAsync(ct);
            var existing = await users.FindByEmailAsync(email) ?? await users.FindByNameAsync(email);
            // An administrator removed earlier can be added again; any other account stays what it is.
            if (existing is not null && (!existing.IsPlatformAccount || await PlatformRoles.IsAdminAsync(db, existing.Id, ct)))
                return Conflict("That email address already has an account. A platform administrator needs a separate account with its own address.");

            if (existing is null)
            {
                user = new User
                {
                    UserName = email, Email = email, FullName = request.FullName.Trim(),
                    IsActive = true, IsPlatformAccount = true
                };
                // A random password nobody ever sees; the new administrator sets their own with the emailed code.
                var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)) + "aA1!";
                var created = await users.CreateAsync(user, secret);
                if (!created.Succeeded) return Conflict("The account could not be created. Check the email address.");
            }
            else
            {
                user = existing;
                user.FullName = request.FullName.Trim();
                user.IsActive = true;
                user.SuspendedAt = null;
                await users.UpdateSecurityStampAsync(user);
            }

            await PlatformAdminAccounts.GrantAsync(db, user.Id, ct);
            audit.Add(AccountAuditEventTypes.PlatformAdminAdded, user.Id, ctx, actorId, reason: request.Reason.Trim());
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        var sent = await resets.SendCodeAsync(user, ct, "You have been added as a platform administrator.");
        return ServiceResults.Created($"/api/admin/accounts/{user.Id}", new AdminAdded(user.Id, sent));
    }

    public async Task<ServiceResult> RemoveAdminAsync(
        RequestContext ctx, int actorId, int id, AdminActionRequest request, CancellationToken ct)
    {
        if (Invalid(request) is { } invalid) return invalid;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockPlatformAccountsAsync(ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null || !await PlatformRoles.IsAdminAsync(db, id, ct)) return ServiceResults.NotFound();
        if (await IsLastActiveAdminAsync(id, ct)) return Conflict(LastAdminMessage, "last_platform_admin");

        var membership = await db.UserRoles.Where(r => r.UserId == id &&
            db.Roles.Any(role => role.Id == r.RoleId && role.Name == PlatformRoles.Admin)).ToListAsync(ct);
        db.UserRoles.RemoveRange(membership);
        user.IsActive = false;
        user.SuspendedAt = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        await sessions.RevokeAllAsync(id, ct);
        audit.Add(AccountAuditEventTypes.PlatformAdminRemoved, id, ctx, actorId, reason: request.Reason.Trim());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.NoContent();
    }

    // Held until the transaction ends, so two administrators cannot remove each other at the same moment.
    private Task LockPlatformAccountsAsync(CancellationToken ct) =>
        db.Users.FromSql($"SELECT * FROM [Users] WITH (UPDLOCK, HOLDLOCK) WHERE [IsPlatformAccount] = 1")
            .AsNoTracking().Select(u => u.Id).ToListAsync(ct);

    private async Task<bool> IsLastActiveAdminAsync(int userId, CancellationToken ct) =>
        await PlatformAdminAccounts.Active(db).AnyAsync(u => u.Id == userId, ct) &&
        !await PlatformAdminAccounts.Active(db).AnyAsync(u => u.Id != userId, ct);

    private static ServiceResult? Invalid(AdminActionRequest request)
    {
        var errors = AdminActionRequestValidator.Instance.Check(request);
        return errors.Count > 0 ? ServiceResults.ValidationProblem(errors) : null;
    }

    private static ServiceResult Conflict(string message, string? code = null) =>
        ServiceResults.Conflict(code is null ? new { message } : new { code, message });
}
