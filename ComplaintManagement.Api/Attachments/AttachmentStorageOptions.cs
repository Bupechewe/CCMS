namespace ComplaintManagement.Api.Attachments;

public sealed class AttachmentStorageOptions
{
    // Resolved relative to the API content root. This directory must not be under wwwroot.
    public string RootPath { get; set; } = "../../ccms-private-storage";
    public int RetentionDays { get; set; } = 30;
}
