using ComplaintManagement.Application.Validators;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public interface IOrganizationService
{
    Task<ServiceResult> GetOrganizations(RequestContext ctx, CancellationToken ct);
    Task<ServiceResult> GetOrganizationsByOrganizationId(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> PostOrganizations(RequestContext ctx, CreateOrganizationRequest request, CancellationToken ct);
}

public sealed class OrganizationService(IApplicationDbContext db) : IOrganizationService
{
    public async Task<ServiceResult> GetOrganizations(RequestContext ctx, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId))
            return ServiceResults.Unauthorized();

        return ServiceResults.Ok(await AccountMemberships.ReadAsync(userId, db, ct));
    }

    public async Task<ServiceResult> GetOrganizationsByOrganizationId(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId))
            return ServiceResults.Unauthorized();

        var userIsActive = await db.Users.AnyAsync(u => u.Id == userId && u.IsActive, ct);
        if (!userIsActive)
            return ServiceResults.Forbid();

        var organization = await db.OrganizationMemberships
            .AsNoTracking()
            .Where(m => m.OrganizationId == organizationId &&
                        m.UserId == userId &&
                        m.IsActive &&
                        m.Organization.IsActive)
            .Select(m => new
            {
                m.Organization.Id,
                m.Organization.Name,
                m.Organization.Slug,
                m.Role,
                m.JoinedAt,
                m.Organization.SetupCompletedAt,
                m.Organization.CreatedAt
            })
            .SingleOrDefaultAsync(ct);

        return organization is null ? ServiceResults.Forbid() : ServiceResults.Ok(organization);
    }

    public async Task<ServiceResult> PostOrganizations(RequestContext ctx, CreateOrganizationRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId))
            return ServiceResults.Unauthorized();

        var errors = CreateOrganizationRequestValidator.Instance.Check(request);
        if (errors.Count > 0)
            return ServiceResults.ValidationProblem(errors);

        var name = request.Name.Trim();
        var slug = request.Slug.Trim().ToLowerInvariant();

        if (name.Length is < 2 or > 200)
            return ServiceResults.BadRequest(new { message = "Organization name must contain 2–200 characters." });

        if (!System.Text.RegularExpressions.Regex.IsMatch(
            slug, @"^[a-z0-9]+(?:-[a-z0-9]+)*$"))
            return ServiceResults.BadRequest(new
            {
                message = "Slug must contain only lowercase letters, numbers and single hyphens between segments."
            });

        var userIsActive = await db.Users.AnyAsync(
            u => u.Id == userId && u.IsActive && u.EmailConfirmed && !u.IsPlatformAccount, ct);

        if (!userIsActive)
            return ServiceResults.Forbid();

        var profileError = OrganizationProfileService.ValidateOptionalProfile(request);
        if (profileError is not null) return profileError;

        var now = DateTime.UtcNow;
        var organization = new Organization
        {
            Name = name,
            Slug = slug,
            Description = request.Description,
            Website = request.Website,
            PublicContactEmail = request.PublicContactEmail,
            CreatedAt = now,
            IsActive = true
        };

        var membership = new OrganizationMembership
        {
            Organization = organization,
            UserId = userId,
            Role = "Owner",
            JoinedAt = now,
            IsActive = true
        };

        db.Organizations.Add(organization);
        db.OrganizationMemberships.Add(membership);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SaveChangesAsync(ct);
            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = organization.Id, ActorUserId = userId, TargetUserId = userId,
                OccurredAt = now, EventType = "OrganizationCreated"
            });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.GetBaseException() is SqlException sqlException &&
                  (sqlException.Number == 2601 || sqlException.Number == 2627) &&
                  sqlException.Message.Contains("IX_Organizations_Slug", StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResults.Conflict(new
            {
                message = "An organization with this slug already exists."
            });
        }

        return ServiceResults.Created(
            $"/api/organizations/{organization.Id}",
            new
            {
                organization.Id,
                organization.Name,
                organization.Slug,
                membership.Role,
                membership.JoinedAt,
                organization.AllowRegisteredSubmissions,
                organization.SetupCompletedAt,
                organization.CreatedAt
            });
    }
}
