namespace ComplaintManagement.Application.Common;

public static class AttachmentFilePolicy
{
    public const long MaximumFileSizeBytes = 10 * 1024 * 1024;
    public const int MaximumFileNameLength = 255;
    public const int MaximumRetainedAttachmentsPerComplaint = 20;
    public const long MaximumRetainedBytesPerComplaint = 50 * 1024 * 1024;

    public static string SanitizeFileName(string? suppliedName)
    {
        if (string.IsNullOrWhiteSpace(suppliedName))
            throw new AttachmentValidationException("A file name is required.");

        var leaf = Path.GetFileName(suppliedName.Replace('\\', '/'));
        var safe = new string(leaf.Where(c => !char.IsControl(c)).ToArray()).Trim().Trim('.');
        if (safe.Length == 0)
            throw new AttachmentValidationException("The file name is invalid.");
        if (safe.Length > MaximumFileNameLength)
        {
            var extension = Path.GetExtension(safe);
            safe = safe[..(MaximumFileNameLength - extension.Length)] + extension;
        }
        if (!TryGetContentType(safe, out _))
            throw new AttachmentValidationException("Only PDF, PNG, JPEG, and plain-text (.txt) files are accepted.");
        return safe;
    }

    // Anonymous complainants' own file names are never kept because they can reveal who they are.
    public static string AnonymousFileName(int sequence, string safeFileName) =>
        $"attachment-{sequence}{Path.GetExtension(safeFileName).ToLowerInvariant()}";

    public static bool TryGetContentType(string fileName, out string contentType)
    {
        contentType = Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".txt" => "text/plain; charset=utf-8",
            _ => string.Empty
        };
        return contentType.Length > 0;
    }

    public static bool HasValidSignature(string fileName, ReadOnlySpan<byte> header)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
        {
            ".pdf" => header.Length >= 5 && header[..5].SequenceEqual("%PDF-"u8),
            ".png" => header.Length >= 8 && header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            ".jpg" or ".jpeg" => header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".txt" => !header.Contains((byte)0),
            _ => false
        };
    }

}

public sealed class AttachmentValidationException(string message) : Exception(message) { }
