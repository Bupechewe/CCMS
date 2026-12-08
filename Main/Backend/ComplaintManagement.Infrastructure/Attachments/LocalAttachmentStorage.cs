using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Interfaces;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Infrastructure.Attachments;

/// <summary>Single-instance local storage. Files are opaque, private, and never addressed by user-supplied paths.</summary>
public sealed class LocalAttachmentStorage : IAttachmentStorage
{
    private readonly string _root;

    public LocalAttachmentStorage(IOptions<AttachmentStorageOptions> options, IWebHostEnvironment environment)
    {
        var configured = options.Value.RootPath;
        if (string.IsNullOrWhiteSpace(configured))
            throw new InvalidOperationException("AttachmentStorage:RootPath must be configured.");

        _root = Path.IsPathRooted(configured)
            ? Path.GetFullPath(configured)
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configured));

        var webRoot = Path.GetFullPath(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"));
        var relative = Path.GetRelativePath(webRoot, _root);
        if (relative == "." || (!relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && relative != ".." && !Path.IsPathRooted(relative)))
            throw new InvalidOperationException("Attachment storage must be outside the web root.");

        Directory.CreateDirectory(_root);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>Writes and removes a small file, for the health check.</summary>
    internal bool CanWrite()
    {
        var probe = Path.Combine(_root, "." + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + ".probe");
        try
        {
            File.WriteAllBytes(probe, [0]);
            File.Delete(probe);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task<StoredAttachment> SaveAsync(Stream source, string originalFileName, CancellationToken cancellationToken)
    {
        var safeName = AttachmentFilePolicy.SanitizeFileName(originalFileName);
        if (!AttachmentFilePolicy.TryGetContentType(safeName, out var contentType))
            throw new AttachmentValidationException("The file type is not supported.");

        var temporaryName = "." + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + ".tmp";
        var temporaryPath = Path.Combine(_root, temporaryName);
        var storageKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var finalPath = GetPath(storageKey);
        long total = 0;
        var header = new byte[4096];
        var headerLength = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var movedToFinalPath = false;

        try
        {
            await using (var destination = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[64 * 1024];
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
                {
                    total += read;
                    if (total > AttachmentFilePolicy.MaximumFileSizeBytes)
                        throw new AttachmentValidationException("The file exceeds the 10 MB size limit.");
                    if (headerLength < header.Length)
                    {
                        var copy = Math.Min(read, header.Length - headerLength);
                        buffer.AsSpan(0, copy).CopyTo(header.AsSpan(headerLength));
                        headerLength += copy;
                    }
                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
                await destination.FlushAsync(cancellationToken);
            }

            if (total == 0)
                throw new AttachmentValidationException("Empty files cannot be uploaded.");
            if (!AttachmentFilePolicy.HasValidSignature(safeName, header.AsSpan(0, headerLength)))
                throw new AttachmentValidationException("The file content does not match its extension.");
            if (Path.GetExtension(safeName).Equals(".txt", StringComparison.OrdinalIgnoreCase))
                await ValidateUtf8TextAsync(temporaryPath, cancellationToken);

            var sha256 = hash.GetHashAndReset();
            if (ImageFormatFor(safeName) is { } imageFormat)
            {
                // Photos are rewritten from their pixels so no hidden metadata (location, device, owner) is stored.
                var original = await File.ReadAllBytesAsync(temporaryPath, cancellationToken);
                var cleaned = await Task.Run(() => ImageMetadataRemover.Clean(original, imageFormat), cancellationToken);
                if (cleaned.LongLength > AttachmentFilePolicy.MaximumFileSizeBytes)
                    throw new AttachmentValidationException(
                        "The image is larger than 10 MB once private metadata is removed. Please upload a smaller image.");
                await File.WriteAllBytesAsync(temporaryPath, cleaned, cancellationToken);
                total = cleaned.LongLength;
                sha256 = SHA256.HashData(cleaned);
            }

            File.Move(temporaryPath, finalPath, overwrite: false);
            movedToFinalPath = true;
            return new StoredAttachment(storageKey, total, Convert.ToHexString(sha256), safeName, contentType);
        }
        catch
        {
            TryDelete(temporaryPath);
            if (movedToFinalPath) TryDelete(finalPath);
            throw;
        }
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsValidStorageKey(storageKey)) return Task.FromResult<Stream?>(null);
        var path = GetPath(storageKey);
        if (!File.Exists(path)) return Task.FromResult<Stream?>(null);
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsValidStorageKey(storageKey)) throw new InvalidOperationException("The attachment storage key is invalid.");
        var path = GetPath(storageKey);
        File.Delete(path); // File.Delete is idempotent for missing files; I/O failures remain retryable.
        return Task.CompletedTask;
    }

    public async Task ReplaceAsync(string storageKey, byte[] content, CancellationToken cancellationToken)
    {
        if (!IsValidStorageKey(storageKey)) throw new InvalidOperationException("The attachment storage key is invalid.");
        var path = GetPath(storageKey);
        if (!File.Exists(path)) throw new FileNotFoundException("The attachment file does not exist.");
        var temporaryPath = Path.Combine(_root, "." + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken);
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private static async Task ValidateUtf8TextAsync(string path, CancellationToken ct)
    {
        try
        {
            await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(source, new System.Text.UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
            var chars = new char[4096];
            int read;
            while ((read = await reader.ReadAsync(chars.AsMemory(), ct)) > 0)
            {
                if (Array.IndexOf(chars, '\0', 0, read) >= 0)
                    throw new AttachmentValidationException("Plain-text files cannot contain NUL characters.");
            }
        }
        catch (System.Text.DecoderFallbackException)
        {
            throw new AttachmentValidationException("Plain-text files must be valid UTF-8.");
        }
    }

    public static SkiaSharp.SKEncodedImageFormat? ImageFormatFor(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" => SkiaSharp.SKEncodedImageFormat.Png,
            ".jpg" or ".jpeg" => SkiaSharp.SKEncodedImageFormat.Jpeg,
            _ => null
        };

    private string GetPath(string key) => Path.Combine(_root, key + ".bin");
    private static bool IsValidStorageKey(string? key) => key is { Length: 64 } && key.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
