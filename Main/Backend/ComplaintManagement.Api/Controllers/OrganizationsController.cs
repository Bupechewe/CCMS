using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static ComplaintManagement.Api.Controllers.ControllerHelpers;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationsController : ControllerBase
{
    [HttpGet("organizations")]
    public async Task<IResult> GetOrganizations([FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId))
            return Results.Unauthorized();

        return Results.Ok(await AccountController.ReadMembershipsAsync(userId, db, ct));
    }

    [HttpGet("organizations/{organizationId:int}")]
    public async Task<IResult> GetOrganizationsByOrganizationId(int organizationId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId))
            return Results.Unauthorized();

        var userIsActive = await db.Users.AnyAsync(u => u.Id == userId && u.IsActive, ct);
        if (!userIsActive)
            return Results.Forbid();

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

        return organization is null ? Results.Forbid() : Results.Ok(organization);
    }

    [HttpPost("organizations")]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostOrganizations([FromBody] CreateOrganizationRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId))
            return Results.Unauthorized();

        var errors = Validate(request);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var name = request.Name.Trim();
        var slug = request.Slug.Trim().ToLowerInvariant();

        if (name.Length is < 2 or > 200)
            return Results.BadRequest(new { message = "Organization name must contain 2–200 characters." });

        if (!System.Text.RegularExpressions.Regex.IsMatch(
            slug, @"^[a-z0-9]+(?:-[a-z0-9]+)*$"))
            return Results.BadRequest(new
            {
                message = "Slug must contain only lowercase letters, numbers and single hyphens between segments."
            });

        var userIsActive = await db.Users.AnyAsync(
            u => u.Id == userId && u.IsActive && u.EmailConfirmed, ct);

        if (!userIsActive)
            return Results.Forbid();

        var profileError = OrganizationProfileController.ValidateOptionalProfile(request);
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
            return Results.Conflict(new
            {
                message = "An organization with this slug already exists."
            });
        }

        return Results.Created(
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
