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
    [HttpPost("organizations/{organizationId:int}/complaints")]
    public Task<IResult> PostOrganizationsComplaints(int organizationId, [FromBody] CreateComplaintRequest request, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.PostOrganizationsComplaints(ctx, organizationId, request, ct));

    [HttpGet("organizations/{organizationId:int}/complaints")]
    public Task<IResult> GetOrganizationsComplaints(int organizationId, int? page, int? pageSize, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaints(ctx, organizationId, page, pageSize, ct));

    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}")]
    public Task<IResult> GetOrganizationsComplaintsByComplaintId(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsByComplaintId(ctx, organizationId, complaintId, ct));

    [HttpPatch("organizations/{organizationId:int}/complaints/{complaintId:int}/assignment")]
    public Task<IResult> PatchOrganizationsComplaintsAssignment(int organizationId, int complaintId, [FromBody] UpdateComplaintAssignmentRequest request, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.PatchOrganizationsComplaintsAssignment(ctx, organizationId, complaintId, request, ct));

    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/assignment-history")]
    public Task<IResult> GetOrganizationsComplaintsAssignmentHistory(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsAssignmentHistory(ctx, organizationId, complaintId, ct));

    [HttpPatch("organizations/{organizationId:int}/complaints/{complaintId:int}/status")]
    public Task<IResult> PatchOrganizationsComplaintsStatus(int organizationId, int complaintId, [FromBody] UpdateComplaintStatusRequest request, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.PatchOrganizationsComplaintsStatus(ctx, organizationId, complaintId, request, ct));

    [HttpPatch("organizations/{organizationId:int}/complaints/{complaintId:int}/priority")]
    public Task<IResult> PatchOrganizationsComplaintsPriority(int organizationId, int complaintId, [FromBody] UpdateComplaintPriorityRequest request, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.PatchOrganizationsComplaintsPriority(ctx, organizationId, complaintId, request, ct));

    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/lifecycle-history")]
    public Task<IResult> GetOrganizationsComplaintsLifecycleHistory(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsLifecycleHistory(ctx, organizationId, complaintId, ct));

    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/priority-history")]
    public Task<IResult> GetOrganizationsComplaintsPriorityHistory(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsPriorityHistory(ctx, organizationId, complaintId, ct));
}
