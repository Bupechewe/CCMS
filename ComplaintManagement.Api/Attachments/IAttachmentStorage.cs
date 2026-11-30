namespace ComplaintManagement.Api.Attachments;

public sealed record StoredAttachment(string StorageKey, long SizeBytes, string Sha256Hash, string OriginalFileName, string ContentType);

public interface IAttachmentStorage
{
    Task<StoredAttachment> SaveAsync(Stream source, string originalFileName, CancellationToken cancellationToken);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}
