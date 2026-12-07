namespace ComplaintManagement.Application.Common;

/// <summary>An uploaded file as the services see it: a name, a size and a way to read it.</summary>
public sealed record UploadedFile(string FileName, long Length, Func<Stream> OpenReadStream);
