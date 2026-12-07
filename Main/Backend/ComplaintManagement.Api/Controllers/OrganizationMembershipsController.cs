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
    [HttpGet("organizations/{organizationId:int}/members/{membershipId:int?}")]
    [Authorize]
    public Task<IResult> GetOrganizationsMembers(int organizationId, int? membershipId, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.GetOrganizationsMembers(ctx, organizationId, membershipId, ct));

    [HttpPatch("organizations/{organizationId:int}/members/{membershipId:int}/role")]
    [Authorize]
    public Task<IResult> PatchOrganizationsMembersRole(int organizationId, int membershipId, [FromBody] UpdateOrganizationMembershipRoleRequest request, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.PatchOrganizationsMembersRole(ctx, organizationId, membershipId, request, ct));

    [HttpDelete("organizations/{organizationId:int}/members/{membershipId:int}")]
    [Authorize]
    public Task<IResult> DeleteOrganizationsMembers(int organizationId, int membershipId, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.DeleteOrganizationsMembers(ctx, organizationId, membershipId, ct));

    [HttpPost("organizations/{organizationId:int}/members/{membershipId:int}/reactivate")]
    [Authorize]
    public Task<IResult> PostOrganizationsMembersReactivate(int organizationId, int membershipId, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.PostOrganizationsMembersReactivate(ctx, organizationId, membershipId, ct));

    [HttpPost("organizations/{organizationId:int}/ownership/transfer")]
    [Authorize]
    public Task<IResult> PostOrganizationsOwnershipTransfer(int organizationId, [FromBody] TransferOrganizationOwnershipRequest request, CancellationToken ct, [FromServices] IMembershipService service)
        => this.RunAsync(ctx => service.PostOrganizationsOwnershipTransfer(ctx, organizationId, request, ct));

    [HttpPost("organizations/{organizationId:int}/invitations")]
    [Authorize]
    [EnableRateLimiting("auth")]
    public Task<IResult> PostOrganizationsInvitations(int organizationId, [FromBody] CreateOrganizationInvitationRequest request, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.PostOrganizationsInvitations(ctx, organizationId, request, ct));

    [HttpGet("organizations/{organizationId:int}/invitations")]
    [Authorize]
    public Task<IResult> GetOrganizationsInvitations(int organizationId, bool? includeHistory, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.GetOrganizationsInvitations(ctx, organizationId, includeHistory, ct));

    [HttpDelete("organizations/{organizationId:int}/invitations/{invitationId:int}")]
    [Authorize]
    public Task<IResult> DeleteOrganizationsInvitations(int organizationId, int invitationId, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.DeleteOrganizationsInvitations(ctx, organizationId, invitationId, ct));

    [HttpPost("public/invitations/preview")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public Task<IResult> PostPublicInvitationsPreview([FromBody] AcceptOrganizationInvitationRequest request, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.PostPublicInvitationsPreview(ctx, request, ct));

    [HttpPost("organizations/invitations/accept")]
    [Authorize]
    [EnableRateLimiting("auth")]
    public Task<IResult> PostOrganizationsInvitationsAccept([FromBody] AcceptOrganizationInvitationRequest request, CancellationToken ct, [FromServices] IInvitationService service)
        => this.RunAsync(ctx => service.PostOrganizationsInvitationsAccept(ctx, request, ct));
}
