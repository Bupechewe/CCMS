using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class NotificationPreferenceController : ControllerBase
{
    /// <summary>Your notification choices.</summary>
    /// <remarks>Access: Any active member of the organization, for their own items.</remarks>
    [ProducesResponseType<NotificationPreferencesResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/notifications/preferences/")]
    public Task<IResult> GetPreferencesAsync(int organizationId, CancellationToken ct, [FromServices] INotificationPreferenceService service)
        => this.RunAsync(ctx => service.GetPreferencesAsync(ctx, organizationId, ct));

    /// <summary>Change your notification choices.</summary>
    /// <remarks>Access: Any active member of the organization, for their own items.</remarks>
    [ProducesResponseType<NotificationPreferencesResponse>(200)]
    [HttpPut("organizations/{organizationId:int}/notifications/preferences/")]
    public Task<IResult> UpdatePreferencesAsync(int organizationId, [FromBody] UpdateNotificationPreferencesRequest request, CancellationToken ct, [FromServices] INotificationPreferenceService service)
        => this.RunAsync(ctx => service.UpdatePreferencesAsync(ctx, organizationId, request, ct));
}
