using ComplaintManagement.Api.Filters;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api/me/notifications")]
[Authorize]
[NoStoreResponse]
public sealed class AccountNotificationController : ControllerBase
{
    /// <summary>Your notifications from every organization and your own complaints, newest first.</summary>
    /// <remarks>Access: Any signed-in account, for its own items.</remarks>
    [ProducesResponseType<AccountNotificationPage>(200)]
    [HttpGet]
    public Task<IResult> ListAsync(int? limit, long? beforeId, bool? unreadOnly, CancellationToken ct, [FromServices] IAccountNotificationService service)
        => this.RunAsync(ctx => service.ListAsync(ctx, limit, beforeId, unreadOnly, ct));

    /// <summary>How many of your notifications are unread.</summary>
    /// <remarks>Access: Any signed-in account, for its own items.</remarks>
    [ProducesResponseType<AccountUnreadCountResponse>(200)]
    [HttpGet("unread-count")]
    public Task<IResult> GetUnreadCountAsync(CancellationToken ct, [FromServices] IAccountNotificationService service)
        => this.RunAsync(ctx => service.GetUnreadCountAsync(ctx, ct));

    /// <summary>Open a notification: marks it read and says where it leads, if you may still go there.</summary>
    /// <remarks>Access: Any signed-in account, for its own items.</remarks>
    [ProducesResponseType<OpenedNotificationResponse>(200)]
    [HttpPost("{notificationId:long}/open")]
    public Task<IResult> OpenAsync(long notificationId, CancellationToken ct, [FromServices] IAccountNotificationService service)
        => this.RunAsync(ctx => service.OpenAsync(ctx, notificationId, ct));

    /// <summary>Mark one of your notifications as read.</summary>
    /// <remarks>Access: Any signed-in account, for its own items.</remarks>
    [ProducesResponseType<NotificationReadResponse>(200)]
    [HttpPatch("{notificationId:long}/read")]
    public Task<IResult> MarkReadAsync(long notificationId, CancellationToken ct, [FromServices] IAccountNotificationService service)
        => this.RunAsync(ctx => service.MarkReadAsync(ctx, notificationId, ct));

    /// <summary>Mark all of your notifications as read.</summary>
    /// <remarks>Access: Any signed-in account, for its own items.</remarks>
    [ProducesResponseType<MarkAllReadResponse>(200)]
    [HttpPost("read-all")]
    public Task<IResult> MarkAllReadAsync(CancellationToken ct, [FromServices] IAccountNotificationService service)
        => this.RunAsync(ctx => service.MarkAllReadAsync(ctx, ct));

    /// <summary>Your choices for updates on complaints in organizations you do not belong to.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<AccountNotificationPreferencesResponse>(200)]
    [HttpGet("preferences")]
    public Task<IResult> GetPreferencesAsync(CancellationToken ct, [FromServices] IAccountNotificationService service)
        => this.RunAsync(ctx => service.GetPreferencesAsync(ctx, ct));

    /// <summary>Change those choices.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<AccountNotificationPreferencesResponse>(200)]
    [HttpPut("preferences")]
    public Task<IResult> UpdatePreferencesAsync([FromBody] UpdateNotificationPreferencesRequest request, CancellationToken ct, [FromServices] IAccountNotificationService service)
        => this.RunAsync(ctx => service.UpdatePreferencesAsync(ctx, request, ct));
}
