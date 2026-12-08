using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Services.Complaints;
using ComplaintManagement.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ComplaintsController : ControllerBase
{
    /// <summary>Submit a complaint as a member.</summary>
    /// <remarks>Access: Any active member, when the organization accepts registered submissions.</remarks>
    [ProducesResponseType<ComplaintCreatedResponse>(201)]
    [AcceptsIdempotencyKey]
    [HttpPost("organizations/{organizationId:int}/complaints")]
    public Task<IResult> PostOrganizationsComplaints(int organizationId, [FromBody] CreateComplaintRequest request, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.PostOrganizationsComplaints(ctx, organizationId, request, ct));

    /// <summary>List complaints, newest first. The total is in the X-Total-Count header.</summary>
    /// <remarks>Access: Owner, Administrator or read-only Member (all complaints); ComplaintHandler (assigned only). Your own submissions are left out.</remarks>
    [ProducesResponseType<ComplaintListItem[]>(200)]
    [HttpGet("organizations/{organizationId:int}/complaints")]
    public Task<IResult> GetOrganizationsComplaints(int organizationId, int? page, int? pageSize, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaints(ctx, organizationId, page, pageSize, ct));

    /// <summary>One complaint and what the caller may do with it.</summary>
    /// <remarks>Access: Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<ComplaintDetailResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}")]
    public Task<IResult> GetOrganizationsComplaintsByComplaintId(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsByComplaintId(ctx, organizationId, complaintId, ct));

    /// <summary>Assign or unassign a handler.</summary>
    /// <remarks>Access: Owner or Administrator of the organization. Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<AssignmentChangedResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPatch("organizations/{organizationId:int}/complaints/{complaintId:int}/assignment")]
    public Task<IResult> PatchOrganizationsComplaintsAssignment(int organizationId, int complaintId, [FromBody] UpdateComplaintAssignmentRequest request, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.PatchOrganizationsComplaintsAssignment(ctx, organizationId, complaintId, request, ct));

    /// <summary>Who the complaint has been assigned to.</summary>
    /// <remarks>Access: Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<AssignmentHistoryItem[]>(200)]
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/assignment-history")]
    public Task<IResult> GetOrganizationsComplaintsAssignmentHistory(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsAssignmentHistory(ctx, organizationId, complaintId, ct));

    /// <summary>Move a complaint to another workflow state.</summary>
    /// <remarks>Access: Owner or Administrator; ComplaintHandler on assigned complaints. Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<StatusChangedResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPatch("organizations/{organizationId:int}/complaints/{complaintId:int}/status")]
    public Task<IResult> PatchOrganizationsComplaintsStatus(int organizationId, int complaintId, [FromBody] UpdateComplaintStatusRequest request, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.PatchOrganizationsComplaintsStatus(ctx, organizationId, complaintId, request, ct));

    /// <summary>Change a complaint's priority.</summary>
    /// <remarks>Access: Owner or Administrator; ComplaintHandler on assigned complaints. Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<PriorityChangedResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPatch("organizations/{organizationId:int}/complaints/{complaintId:int}/priority")]
    public Task<IResult> PatchOrganizationsComplaintsPriority(int organizationId, int complaintId, [FromBody] UpdateComplaintPriorityRequest request, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.PatchOrganizationsComplaintsPriority(ctx, organizationId, complaintId, request, ct));

    /// <summary>Workflow state changes.</summary>
    /// <remarks>Access: Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<LifecycleHistoryItem[]>(200)]
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/lifecycle-history")]
    public Task<IResult> GetOrganizationsComplaintsLifecycleHistory(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsLifecycleHistory(ctx, organizationId, complaintId, ct));

    /// <summary>Priority changes.</summary>
    /// <remarks>Access: Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<PriorityHistoryItem[]>(200)]
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/priority-history")]
    public Task<IResult> GetOrganizationsComplaintsPriorityHistory(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsPriorityHistory(ctx, organizationId, complaintId, ct));
}
