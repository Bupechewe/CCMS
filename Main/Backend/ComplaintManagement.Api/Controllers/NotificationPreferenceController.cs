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
    [HttpGet("organizations/{organizationId:int}/notifications/preferences/")]
    public Task<IResult> GetPreferencesAsync(int organizationId, CancellationToken ct, [FromServices] INotificationPreferenceService service)
        => this.RunAsync(ctx => service.GetPreferencesAsync(ctx, organizationId, ct));

    [HttpPut("organizations/{organizationId:int}/notifications/preferences/")]
    public Task<IResult> UpdatePreferencesAsync(int organizationId, [FromBody] UpdateNotificationPreferencesRequest request, CancellationToken ct, [FromServices] INotificationPreferenceService service)
        => this.RunAsync(ctx => service.UpdatePreferencesAsync(ctx, organizationId, request, ct));
}
