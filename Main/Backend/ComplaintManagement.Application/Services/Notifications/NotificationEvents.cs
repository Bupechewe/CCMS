namespace ComplaintManagement.Application.Services.Notifications;

/// <summary>The stored event types and the plain words people read.</summary>
public static class NotificationEvents
{
    public const string Submitted = "ComplaintSubmitted";
    public const string Assigned = "ComplaintAssigned";
    public const string Unassigned = "ComplaintUnassigned";
    public const string StatusChanged = "ComplaintStatusChanged";
    public const string PublicReply = "ComplaintPublicReply";
    public const string ComplainantReplied = "ComplainantReplied";
    public const string ResponseOverdue = "SlaResponseOverdue";
    public const string ResolutionOverdue = "SlaResolutionOverdue";

    public static bool IsSupported(string eventType) => eventType is
        Submitted or Assigned or StatusChanged or PublicReply or ComplainantReplied or
        ResponseOverdue or ResolutionOverdue or Unassigned;

    /// <summary>
    /// Everything else is staff information. A complainant is only ever told about these, so a new
    /// staff event cannot reach them by accident.
    /// </summary>
    public static bool MayReachComplainant(string eventType) => eventType is StatusChanged or PublicReply;

    public static string Name(string eventType, ComplaintAudience audience) => eventType switch
    {
        Submitted => "New complaint submitted",
        Assigned => "A complaint was assigned to you",
        Unassigned => "A complaint needs a new handler",
        StatusChanged => audience == ComplaintAudience.Complainant
            ? "The status of your complaint changed" : "Complaint status changed",
        PublicReply => "New reply from the organization",
        ComplainantReplied => "New reply from the complainant",
        ResponseOverdue => "Response deadline missed",
        ResolutionOverdue => "Resolution deadline missed",
        _ => "Complaint update"
    };

    /// <summary>The same shortening the web application uses (CMP-3F9A…C21D).</summary>
    public static string ShortReference(string reference) =>
        reference.Length > 14 ? $"{reference[..8]}…{reference[^4..]}" : reference;
}
