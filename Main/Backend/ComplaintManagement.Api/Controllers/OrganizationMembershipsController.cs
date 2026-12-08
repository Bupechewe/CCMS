using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Filters;
using ComplaintManagement.Application.Services.Memberships;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class OrganizationMembershipsController : ControllerBase
{
    /// <summary>List members, or one member when an id is given.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<MemberResponse[]>(200)]
    [HttpGet("organizations/{organizationId:int}/members/{membershipId:int?}")]
    [Authorize]
    public Task<IResult> GetOrganizationsMembers(int organizationId, int? membershipId, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.GetOrganizationsMembers(ctx, organizationId, membershipId, ct));

    /// <summary>Change a member's role.</summary>
    /// <remarks>Access: Owner or Administrator of the organization. Only the Owner may grant Administrator.</remarks>
    [ProducesResponseType<MemberRoleChangedResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPatch("organizations/{organizationId:int}/members/{membershipId:int}/role")]
    [Authorize]
    public Task<IResult> PatchOrganizationsMembersRole(int organizationId, int membershipId, [FromBody] UpdateOrganizationMembershipRoleRequest request, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.PatchOrganizationsMembersRole(ctx, organizationId, membershipId, request, ct));

    /// <summary>Deactivate a membership.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpDelete("organizations/{organizationId:int}/members/{membershipId:int}")]
    [Authorize]
    public Task<IResult> DeleteOrganizationsMembers(int organizationId, int membershipId, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.DeleteOrganizationsMembers(ctx, organizationId, membershipId, ct));

    /// <summary>Reactivate a membership.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/{organizationId:int}/members/{membershipId:int}/reactivate")]
    [Authorize]
    public Task<IResult> PostOrganizationsMembersReactivate(int organizationId, int membershipId, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.PostOrganizationsMembersReactivate(ctx, organizationId, membershipId, ct));

    /// <summary>Hand ownership to another member.</summary>
    /// <remarks>Access: Owner of the organization only.</remarks>
    [ProducesResponseType<OwnershipTransferredResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/{organizationId:int}/ownership/transfer")]
    [Authorize]
    public Task<IResult> PostOrganizationsOwnershipTransfer(int organizationId, [FromBody] TransferOrganizationOwnershipRequest request, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.PostOrganizationsOwnershipTransfer(ctx, organizationId, request, ct));

    /// <summary>Invite someone by email.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<InvitationSentResponse>(202)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(503, "application/problem+json")]
    [HttpPost("organizations/{organizationId:int}/invitations")]
    [SensitiveResponse]
    [Authorize]
    [EnableRateLimiting("auth")]
    public Task<IResult> PostOrganizationsInvitations(int organizationId, [FromBody] CreateOrganizationInvitationRequest request, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.PostOrganizationsInvitations(ctx, organizationId, request, ct));

    /// <summary>List invitations.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<InvitationItem[]>(200)]
    [HttpGet("organizations/{organizationId:int}/invitations")]
    [Authorize]
    public Task<IResult> GetOrganizationsInvitations(int organizationId, bool? includeHistory, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.GetOrganizationsInvitations(ctx, organizationId, includeHistory, ct));

    /// <summary>Revoke an invitation.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpDelete("organizations/{organizationId:int}/invitations/{invitationId:int}")]
    [Authorize]
    public Task<IResult> DeleteOrganizationsInvitations(int organizationId, int invitationId, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.DeleteOrganizationsInvitations(ctx, organizationId, invitationId, ct));

    /// <summary>What an invitation link offers.</summary>
    /// <remarks>Access: Anyone holding the invitation token.</remarks>
    [ProducesResponseType<InvitationPreviewResponse>(200)]
    [HttpPost("public/invitations/preview")]
    [SensitiveResponse]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public Task<IResult> PostPublicInvitationsPreview([FromBody] AcceptOrganizationInvitationRequest request, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.PostPublicInvitationsPreview(ctx, request, ct));

    /// <summary>Accept an invitation.</summary>
    /// <remarks>Access: The signed-in account with the invited email address.</remarks>
    [ProducesResponseType<InvitationAcceptedResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/invitations/accept")]
    [SensitiveResponse]
    [Authorize]
    [EnableRateLimiting("auth")]
    public Task<IResult> PostOrganizationsInvitationsAccept([FromBody] AcceptOrganizationInvitationRequest request, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.PostOrganizationsInvitationsAccept(ctx, request, ct));
}
