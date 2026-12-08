using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Domain.Entities;

namespace ComplaintManagement.Application.Mappings;

public static class ComplaintMappings
{
    public static ComplaintCreatedResponse ToCreatedResponse(this Complaint c) => new(
        c.Id, c.PublicReference, c.OrganizationId, c.CategoryId, c.DepartmentId, c.Subject, c.Status, c.SubmittedAt);

    public static ComplaintMessageResponse ToResponse(this ComplaintMessage m, string? author) =>
        new(m.Id, m.MessageType, m.Body, m.CreatedAt, author);

    public static AttachmentResponse ToResponse(this ComplaintAttachment a) => new(
        a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.Sha256Hash, a.Visibility, a.CreatedAt);
}
