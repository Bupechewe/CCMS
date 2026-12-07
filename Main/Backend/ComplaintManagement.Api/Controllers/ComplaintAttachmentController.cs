using Microsoft.AspNetCore.Http.Features;
using ComplaintManagement.Application.Services.Attachments;
using ComplaintManagement.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ComplaintAttachmentController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/attachments")]
    [Authorize]
    [EnableRateLimiting("attachments")]
    public Task<IResult> ListStaffAsync(int organizationId, int complaintId, CancellationToken ct, [FromServices] IAttachmentService service)
        => this.RunAsync(ctx => service.ListStaffAsync(ctx, organizationId, complaintId, ct));

    [HttpPost("organizations/{organizationId:int}/complaints/{complaintId:int}/attachments")]
    [Authorize]
    [EnableRateLimiting("attachments")]
    public Task<IResult> UploadStaffAsync(int organizationId, int complaintId,
        [FromQuery(Name = "visibility")] string? requestedVisibility, CancellationToken ct,
        [FromServices] IAttachmentService service)
        => this.RunAsync(ctx => service.UploadStaffAsync(ctx, organizationId, complaintId, requestedVisibility,
            token => ReadSingleFileAsync(Request, token), ct));

    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/attachments/{attachmentId:long}/download")]
    [Authorize]
    [EnableRateLimiting("attachments")]
    public Task<IResult> DownloadStaffAsync(int organizationId, int complaintId, long attachmentId, CancellationToken ct, [FromServices] IAttachmentService service)
        => this.RunAsync(ctx => service.DownloadStaffAsync(ctx, organizationId, complaintId, attachmentId, ct));

    [HttpDelete("organizations/{organizationId:int}/complaints/{complaintId:int}/attachments/{attachmentId:long}")]
    [Authorize]
    [EnableRateLimiting("attachments")]
    public Task<IResult> DeleteStaffAsync(int organizationId, int complaintId, long attachmentId, string? reason, CancellationToken ct, [FromServices] IAttachmentService service)
        => this.RunAsync(ctx => service.DeleteStaffAsync(ctx, organizationId, complaintId, attachmentId, reason, ct));

    [HttpGet("public/complaints/{reference}/attachments")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> ListPublicAsync(string reference, CancellationToken ct, [FromServices] IAttachmentService service)
        => this.RunAsync(ctx => service.ListPublicAsync(ctx, reference, ct));

    [HttpPost("public/complaints/{reference}/attachments")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> UploadPublicAsync(string reference, CancellationToken ct,
        [FromServices] IAttachmentService service)
        => this.RunAsync(ctx => service.UploadPublicAsync(ctx, reference, token => ReadSingleFileAsync(Request, token), ct));

    [HttpGet("public/complaints/{reference}/attachments/{attachmentId:long}")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> DownloadPublicAsync(string reference, long attachmentId, CancellationToken ct, [FromServices] IAttachmentService service)
        => this.RunAsync(ctx => service.DownloadPublicAsync(ctx, reference, attachmentId, ct));

    [HttpDelete("public/complaints/{reference}/attachments/{attachmentId:long}")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> DeletePublicAsync(string reference, long attachmentId, CancellationToken ct, [FromServices] IAttachmentService service)
        => this.RunAsync(ctx => service.DeletePublicAsync(ctx, reference, attachmentId, ct));

    private const long MaximumRequestBytes = AttachmentFilePolicy.MaximumFileSizeBytes + 64 * 1024;

    // Reading the multipart body is the one HTTP-specific step of an upload, so it stays here.
    // The service calls it at the same point in its checks as before, so the order of responses is unchanged.
    private static async Task<(UploadedFile? File, ServiceResult? Error)> ReadSingleFileAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType)
            return (null, ServiceResults.BadRequest(new { message = "Upload must use multipart/form-data with one file field named 'file'." }));
        var sizeFeature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = MaximumRequestBytes;
        var form = await request.ReadFormAsync(ct);
        if (form.Files.Count != 1 || !string.Equals(form.Files[0].Name, "file", StringComparison.Ordinal))
            return (null, ServiceResults.BadRequest(new { message = "Exactly one multipart file field named 'file' is required." }));
        var file = form.Files[0];
        if (file.Length <= 0 || file.Length > AttachmentFilePolicy.MaximumFileSizeBytes)
            return (null, ServiceResults.BadRequest(new { message = "The file must be between 1 byte and 10 MB." }));
        return (new UploadedFile(file.FileName, file.Length, file.OpenReadStream), null);
    }
}
