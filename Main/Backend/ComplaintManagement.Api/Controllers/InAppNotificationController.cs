using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class InAppNotificationController : ControllerBase
{
    /// <summary>Your notifications, newest first.</summary>
    /// <remarks>Access: Any active member of the organization, for their own items.</remarks>
    [ProducesResponseType<NotificationPage>(200)]
    [HttpGet("organizations/{organizationId:int}/notifications")]
    public Task<IResult> ListAsync(int organizationId, int? limit, long? beforeId, bool? unreadOnly, CancellationToken ct, [FromServices] IInAppNotificationService service)
        => this.RunAsync(ctx => service.ListAsync(ctx, organizationId, limit, beforeId, unreadOnly, ct));

    /// <summary>How many of your notifications are unread.</summary>
    /// <remarks>Access: Any active member of the organization, for their own items.</remarks>
    [ProducesResponseType<UnreadCountResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/notifications/unread-count")]
    public Task<IResult> GetUnreadCountAsync(int organizationId, CancellationToken ct, [FromServices] IInAppNotificationService service)
        => this.RunAsync(ctx => service.GetUnreadCountAsync(ctx, organizationId, ct));

    /// <summary>Mark one of your notifications as read.</summary>
    /// <remarks>Access: Any active member of the organization, for their own items.</remarks>
    [ProducesResponseType<NotificationReadResponse>(200)]
    [HttpPatch("organizations/{organizationId:int}/notifications/{notificationId:long}/read")]
    public Task<IResult> MarkReadAsync(int organizationId, long notificationId, CancellationToken ct, [FromServices] IInAppNotificationService service)
        => this.RunAsync(ctx => service.MarkReadAsync(ctx, organizationId, notificationId, ct));
}
