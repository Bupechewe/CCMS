using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Errors;
using ComplaintManagement.Api.Filters;
using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.Platform;
using ComplaintManagement.Infrastructure.Attachments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.Controllers;

/// <summary>Platform administration: accounts, organizations, administrators, the audit trail and health.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = PlatformAccess.Policy)]
[AllowPlatformAccount]
[NoStoreResponse]
public sealed class PlatformAdminController(
    IPlatformQueryService queries, IPlatformActionService actions) : ControllerBase
{
    private int ActorId => AccountSession.GetUser(HttpContext).Id;

    /// <summary>Counts of accounts, organizations and platform administrators.</summary>
    /// <remarks>Access: Platform administrator. Counts only; no complaint data is read or returned.</remarks>
    [ProducesResponseType<AdminOverview>(200)]
    [HttpGet("overview")]
    public Task<IResult> Overview(CancellationToken ct) => this.RunAsync(_ => queries.OverviewAsync(ct));

    /// <summary>Search accounts by name or email.</summary>
    /// <remarks>Access: Platform administrator.</remarks>
    [ProducesResponseType<AdminPage<AdminAccount>>(200)]
    [HttpGet("accounts")]
    [EnableRateLimiting("search")]
    public Task<IResult> Accounts(string? search, int page = 1, int pageSize = PlatformQueryService.DefaultPageSize, CancellationToken ct = default) =>
        this.RunAsync(_ => queries.AccountsAsync(search, page, pageSize, ct));

    /// <summary>One account and the organizations it belongs to.</summary>
    /// <remarks>Access: Platform administrator.</remarks>
    [ProducesResponseType<AdminAccountDetail>(200)]
    [HttpGet("accounts/{id:int}")]
    public Task<IResult> Account(int id, CancellationToken ct) => this.RunAsync(_ => queries.AccountAsync(id, ct));

    /// <summary>Suspend an account. Every session ends at once.</summary>
    /// <remarks>Access: Platform administrator. A reason is required.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("accounts/{id:int}/suspend")]
    public Task<IResult> SuspendAccount(int id, [FromBody] AdminActionRequest request, CancellationToken ct) =>
        this.RunAsync(ctx => actions.SuspendAccountAsync(ctx, ActorId, id, request, ct));

    /// <summary>Restore a suspended account.</summary>
    /// <remarks>Access: Platform administrator. A reason is required.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("accounts/{id:int}/restore")]
    public Task<IResult> RestoreAccount(int id, [FromBody] AdminActionRequest request, CancellationToken ct) =>
        this.RunAsync(ctx => actions.RestoreAccountAsync(ctx, ActorId, id, request, ct));

    /// <summary>Lift a lock caused by wrong sign-in attempts.</summary>
    /// <remarks>Access: Platform administrator. A reason is required.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("accounts/{id:int}/unlock")]
    public Task<IResult> UnlockAccount(int id, [FromBody] AdminActionRequest request, CancellationToken ct) =>
        this.RunAsync(ctx => actions.UnlockAccountAsync(ctx, ActorId, id, request, ct));

    /// <summary>Email the account holder a password code. The administrator never sees it.</summary>
    /// <remarks>Access: Platform administrator. A reason is required.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(202)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("accounts/{id:int}/password-reset")]
    [EnableRateLimiting("admin-email")]
    public Task<IResult> SendPasswordReset(int id, [FromBody] AdminActionRequest request, CancellationToken ct) =>
        this.RunAsync(ctx => actions.SendPasswordResetAsync(ctx, ActorId, id, request, ct));

    /// <summary>Search organizations by name or address.</summary>
    /// <remarks>Access: Platform administrator.</remarks>
    [ProducesResponseType<AdminPage<AdminOrganization>>(200)]
    [HttpGet("organizations")]
    [EnableRateLimiting("search")]
    public Task<IResult> Organizations(string? search, int page = 1, int pageSize = PlatformQueryService.DefaultPageSize, CancellationToken ct = default) =>
        this.RunAsync(_ => queries.OrganizationsAsync(search, page, pageSize, ct));

    /// <summary>One organization and its owners.</summary>
    /// <remarks>Access: Platform administrator.</remarks>
    [ProducesResponseType<AdminOrganizationDetail>(200)]
    [HttpGet("organizations/{id:int}")]
    public Task<IResult> Organization(int id, CancellationToken ct) => this.RunAsync(_ => queries.OrganizationAsync(id, ct));

    /// <summary>How much the next cleanup would delete if the organization were restored now.</summary>
    /// <remarks>Access: Platform administrator. Counts only.</remarks>
    [ProducesResponseType<RestorePreview>(200)]
    [HttpGet("organizations/{id:int}/restore-preview")]
    public Task<IResult> PreviewRestore(int id, [FromServices] IOptions<AnonymousRetentionOptions> anonymous,
        [FromServices] IOptions<AttachmentStorageOptions> attachments, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        DateTime? anonymousDueBy = anonymous.Value.CleanupInterval() is { } interval ? now + interval : null;
        var retention = Math.Min(attachments.Value.RetentionDays, 3650);
        DateTime? deletedBefore = attachments.Value.CleanupInterval() is { } next && retention > 0
            ? (now + next).AddDays(-retention)
            : null;
        return this.RunAsync(_ => queries.RestorePreviewAsync(id, anonymousDueBy, deletedBefore, ct));
    }

    /// <summary>Suspend an organization.</summary>
    /// <remarks>Access: Platform administrator. A reason is required.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/{id:int}/suspend")]
    public Task<IResult> SuspendOrganization(int id, [FromBody] AdminActionRequest request, CancellationToken ct) =>
        this.RunAsync(ctx => actions.SuspendOrganizationAsync(ctx, ActorId, id, request, ct));

    /// <summary>Restore a suspended organization.</summary>
    /// <remarks>Access: Platform administrator. A reason is required.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/{id:int}/restore")]
    public Task<IResult> RestoreOrganization(int id, [FromBody] AdminActionRequest request, CancellationToken ct) =>
        this.RunAsync(ctx => actions.RestoreOrganizationAsync(ctx, ActorId, id, request, ct));

    /// <summary>The platform administrators.</summary>
    /// <remarks>Access: Platform administrator.</remarks>
    [ProducesResponseType<AdminAccount[]>(200)]
    [HttpGet("admins")]
    public Task<IResult> Admins(CancellationToken ct) => this.RunAsync(_ => queries.AdminsAsync(ct));

    /// <summary>Add a platform administrator with a separate account.</summary>
    /// <remarks>Access: Platform administrator. A reason is required.</remarks>
    [ProducesResponseType<AdminAdded>(201)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("admins")]
    [EnableRateLimiting("admin-email")]
    public Task<IResult> AddAdmin([FromBody] AddPlatformAdminRequest request, CancellationToken ct) =>
        this.RunAsync(ctx => actions.AddAdminAsync(ctx, ActorId, request, ct));

    /// <summary>Remove a platform administrator. The last active one cannot be removed.</summary>
    /// <remarks>Access: Platform administrator. A reason is required.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("admins/{id:int}/remove")]
    public Task<IResult> RemoveAdmin(int id, [FromBody] AdminActionRequest request, CancellationToken ct) =>
        this.RunAsync(ctx => actions.RemoveAdminAsync(ctx, ActorId, id, request, ct));

    /// <summary>The account audit trail: who did what, when and why.</summary>
    /// <remarks>Access: Platform administrator.</remarks>
    [ProducesResponseType<AdminPage<AdminAuditEntry>>(200)]
    [HttpGet("audit")]
    public Task<IResult> Audit(int? userId, int? organizationId, int page = 1, int pageSize = PlatformQueryService.DefaultPageSize, CancellationToken ct = default) =>
        this.RunAsync(_ => queries.AuditAsync(userId, organizationId, page, pageSize, ct));

    /// <summary>Database, email delivery and background job status.</summary>
    /// <remarks>Access: Platform administrator.</remarks>
    [ProducesResponseType<AdminHealth>(200)]
    [HttpGet("health")]
    public async Task<IResult> Health([FromServices] HealthCheckService checks, [FromServices] JobMonitor jobs,
        [FromServices] IConfiguration configuration, CancellationToken ct)
    {
        var report = await checks.CheckHealthAsync(ct);
        // Names and states only: no descriptions, connection details or exception text.
        var states = report.Entries.Select(e => new AdminHealthCheck(e.Key, e.Value.Status.ToString())).ToList();
        var email = report.Entries.TryGetValue("database", out var database) && database.Status == HealthStatus.Healthy
            ? await queries.EmailHealthAsync(configuration.GetValue<bool>("NotificationDelivery:Enabled"), ct)
            : new AdminEmailHealth(configuration.GetValue<bool>("NotificationDelivery:Enabled"), 0, 0, null);
        return Results.Ok(new AdminHealth(states, email,
            jobs.All().Select(j => new AdminJob(j.Name, j.Enabled, j.LastRunAt, j.LastRunSucceeded)).ToList()));
    }
}
