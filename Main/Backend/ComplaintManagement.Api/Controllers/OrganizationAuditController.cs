using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationAuditController : ControllerBase
{
    /// <summary>The organization's audit log.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<AuditEventPage>(200)]
    [HttpGet("organizations/{organizationId:int}/audit-events")]
    public Task<IResult> GetAuditEventsAsync(int organizationId, int? page, int? pageSize, string? eventType, bool? membershipOnly, CancellationToken ct, [FromServices] IOrganizationAuditService service)
        => this.RunAsync(ctx => service.GetAuditEventsAsync(ctx, organizationId, page, pageSize, eventType, membershipOnly, ct));
}
