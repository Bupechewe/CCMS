using Microsoft.Extensions.DependencyInjection;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Infrastructure.Attachments;
using ComplaintManagement.Infrastructure.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace ComplaintManagement.Infrastructure.Jobs;

public sealed record StoredPhotoCleanupReport(
    bool Applied, int Scanned, int WithMetadata, int Cleaned, int AlreadyClean, int Missing, int ChangedOnDisk, int Failed,
    long BytesBefore, long BytesAfter);

/// <summary>
/// Removes hidden metadata from photos uploaded before upload-time cleaning existed. A dry run (the default)
/// only reports. Each applied change updates the stored size and hash in the same transaction that
/// replaces the file, so the record always describes the file on disk. Originals are not kept: back up the
/// database and the attachment folder first.
/// </summary>
public sealed class StoredPhotoCleaner(ComplaintDbContext db, IAttachmentStorage storage)
{
    public async Task<StoredPhotoCleanupReport> RunAsync(bool apply, Action<string>? log, CancellationToken ct)
    {
        int scanned = 0, withMetadata = 0, cleaned = 0, alreadyClean = 0, missing = 0, changed = 0, failed = 0;
        long before = 0, after = 0;

        var ids = await db.ComplaintAttachments.AsNoTracking()
            .Where(a => a.StorageKey != null && a.PurgedAt == null &&
                (a.ContentType == "image/png" || a.ContentType == "image/jpeg"))
            .OrderBy(a => a.Id).Select(a => a.Id).ToListAsync(ct);

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            var row = await db.ComplaintAttachments.SingleOrDefaultAsync(a => a.Id == id, ct);
            if (row?.StorageKey is null || row.PurgedAt is not null) continue;
            scanned++;

            byte[] bytes;
            await using (var stream = await storage.OpenReadAsync(row.StorageKey, ct))
            {
                if (stream is null) { missing++; log?.Invoke($"#{id}: file is missing from storage, skipped."); continue; }
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct);
                bytes = buffer.ToArray();
            }

            if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), row.Sha256Hash, StringComparison.OrdinalIgnoreCase))
            {
                changed++;
                log?.Invoke($"#{id}: the file no longer matches its saved hash, skipped.");
                continue;
            }

            var format = row.ContentType == "image/png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
            if (!ImageMetadataRemover.HasPrivateMetadata(bytes, format)) { alreadyClean++; continue; }
            withMetadata++;

            byte[] result;
            try
            {
                result = await Task.Run(() => ImageMetadataRemover.Clean(bytes, format), ct);
                if (result.LongLength > AttachmentFilePolicy.MaximumFileSizeBytes)
                    throw new AttachmentValidationException("The cleaned image is larger than 10 MB.");
            }
            catch (AttachmentValidationException ex)
            {
                failed++;
                log?.Invoke($"#{id}: could not be cleaned ({ex.Message}), left unchanged.");
                continue;
            }

            if (!apply)
            {
                cleaned++;
                before += bytes.LongLength;
                after += result.LongLength;
                continue;
            }

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            try
            {
                row.SizeBytes = result.LongLength;
                row.Sha256Hash = Convert.ToHexString(SHA256.HashData(result));
                await db.SaveChangesAsync(ct);
                await storage.ReplaceAsync(row.StorageKey, result, ct);
                await transaction.CommitAsync(ct);
                cleaned++;
                before += bytes.LongLength;
                after += result.LongLength;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                db.ChangeTracker.Clear();
                failed++;
                log?.Invoke($"#{id}: could not be saved ({ex.GetType().Name}), left unchanged.");
            }
        }

        return new StoredPhotoCleanupReport(apply, scanned, withMetadata, cleaned, alreadyClean, missing, changed, failed, before, after);
    }
}

/// <summary>
/// Command-line entry: <c>dotnet run --project ComplaintManagement.Api -- --clean-stored-photos [--apply]</c>.
/// The web server is not started. Without <c>--apply</c> nothing is changed.
/// </summary>
public static class StoredPhotoCleanupCommand
{
    public const string Switch = "--clean-stored-photos";

    public static async Task<bool> RunIfRequestedAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        if (!args.Contains(Switch, StringComparer.OrdinalIgnoreCase)) return false;
        var apply = args.Contains("--apply", StringComparer.OrdinalIgnoreCase);

        using var scope = services.CreateScope();
        var cleaner = new StoredPhotoCleaner(
            scope.ServiceProvider.GetRequiredService<ComplaintDbContext>(),
            scope.ServiceProvider.GetRequiredService<IAttachmentStorage>());
        output.WriteLine(apply
            ? "Cleaning stored photos. Changes ARE being saved."
            : "Dry run: nothing is changed. Add --apply to clean the photos.");
        var report = await cleaner.RunAsync(apply, output.WriteLine, CancellationToken.None);
        output.WriteLine($"Photos checked: {report.Scanned}");
        output.WriteLine($"Already clean: {report.AlreadyClean}");
        output.WriteLine($"With hidden data: {report.WithMetadata}");
        output.WriteLine($"{(report.Applied ? "Cleaned" : "Would be cleaned")}: {report.Cleaned} ({report.BytesBefore:N0} -> {report.BytesAfter:N0} bytes)");
        output.WriteLine($"Missing files: {report.Missing}; changed on disk: {report.ChangedOnDisk}; failed: {report.Failed}");
        if (!apply && report.Cleaned > 0)
            output.WriteLine("Back up the database and the attachment folder, stop the API, then run again with --apply.");
        if (report.Failed > 0 || report.ChangedOnDisk > 0 || report.Missing > 0) Environment.ExitCode = 2;
        return true;
    }
}
