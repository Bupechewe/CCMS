using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Application.Services.Idempotency;

/// <summary>
/// Makes a create request safe to repeat. The caller sends an Idempotency-Key header; requests without
/// one behave as before. The record is written inside the same transaction as the data it describes, so
/// either both exist or neither does, and a unique index stops two parallel copies from both committing.
/// </summary>
public interface IIdempotencyService
{
    /// <param name="scope">Who owns the key, so one caller can never see another's result.</param>
    /// <param name="fingerprint">Everything that makes this request what it is; only its hash is kept.</param>
    /// <param name="operation">
    /// Does the work. It must call <see cref="IdempotentAttempt.SaveAsync"/> before committing its transaction.
    /// </param>
    Task<ServiceResult> RunAsync(RequestContext ctx, string scope, object fingerprint,
        Func<IdempotentAttempt, Task<ServiceResult>> operation, CancellationToken ct);

    /// <summary>Deletes expired records and returns how many.</summary>
    Task<int> DeleteExpiredAsync(CancellationToken ct);
}

public sealed class IdempotentAttempt
{
    internal static readonly IdempotentAttempt None = new(null);

    private readonly Func<int, string?, object, CancellationToken, Task>? _save;

    internal IdempotentAttempt(Func<int, string?, object, CancellationToken, Task>? save) => _save = save;

    /// <summary>True when saving failed because a parallel copy of the request saved first.</summary>
    internal bool LostRace { get; set; }

    public Task SaveAsync(int statusCode, string? location, object body, CancellationToken ct) =>
        _save?.Invoke(statusCode, location, body, ct) ?? Task.CompletedTask;
}

public sealed class IdempotencyService(
    IApplicationDbContext db, IPayloadProtector protector, IOptions<IdempotencyOptions> options) : IIdempotencyService
{
    public const string ReplayedHeader = "Idempotency-Replayed";

    public async Task<ServiceResult> RunAsync(RequestContext ctx, string scope, object fingerprint,
        Func<IdempotentAttempt, Task<ServiceResult>> operation, CancellationToken ct)
    {
        var key = ctx.IdempotencyKey;
        if (key is null) return await operation(IdempotentAttempt.None);
        if (!IsValidKey(key))
            return ServiceResults.BadRequest(new
            {
                code = "idempotency_key_invalid",
                message = "Idempotency-Key must be 16 to 100 letters, digits, hyphens or underscores."
            });

        var keyHash = Hash(key);
        var requestHash = Hash(JsonSerializer.Serialize(fingerprint, fingerprint.GetType(), JsonSerializerOptions.Web));
        if (await FindAsync(ctx, scope, keyHash, requestHash, ct) is { } earlier) return earlier;

        IdempotentAttempt attempt = null!;
        attempt = new IdempotentAttempt(async (status, location, body, token) =>
        {
            var now = DateTime.UtcNow;
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Scope = scope,
                KeyHash = keyHash,
                RequestHash = requestHash,
                StatusCode = status,
                Location = location,
                ProtectedResponse = protector.Protect(
                    JsonSerializer.Serialize(body, body.GetType(), JsonSerializerOptions.Web)),
                CreatedAt = now,
                ExpiresAt = now + options.Value.Retention()
            });
            try
            {
                await db.SaveChangesAsync(token);
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                attempt.LostRace = true;
                throw;
            }
        });

        try
        {
            return await operation(attempt);
        }
        catch (DbUpdateException) when (attempt.LostRace)
        {
            // The operation's transaction has been rolled back. Return what the other copy created.
            db.ChangeTracker.Clear();
            return await FindAsync(ctx, scope, keyHash, requestHash, ct) ?? ServiceResults.Conflict(new
            {
                code = "idempotency_in_progress",
                message = "This request is already being processed. Try again in a moment."
            });
        }
    }

    public Task<int> DeleteExpiredAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return db.IdempotencyRecords.Where(r => r.ExpiresAt <= now).ExecuteDeleteAsync(ct);
    }

    private async Task<ServiceResult?> FindAsync(
        RequestContext ctx, string scope, string keyHash, string requestHash, CancellationToken ct)
    {
        var record = await db.IdempotencyRecords.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Scope == scope && r.KeyHash == keyHash, ct);
        if (record is null) return null;
        if (record.ExpiresAt <= DateTime.UtcNow)
        {
            await db.IdempotencyRecords.Where(r => r.Id == record.Id).ExecuteDeleteAsync(ct);
            return null;
        }

        if (record.RequestHash != requestHash)
            return ServiceResults.Conflict(new
            {
                code = "idempotency_key_reused",
                message = "This request key was already used for different content. Submit again."
            });

        JsonElement body;
        try
        {
            using var document = JsonDocument.Parse(protector.Unprotect(record.ProtectedResponse));
            body = document.RootElement.Clone();
        }
        catch (CryptographicException)
        {
            // The encryption keys changed. Refusing is safer than creating the same thing twice.
            return ServiceResults.Conflict(new
            {
                code = "idempotency_result_unavailable",
                message = "This request was already completed. Reload the page to see the result."
            });
        }

        ctx.ResponseHeaders[ReplayedHeader] = "true";
        return record.Location is null
            ? ServiceResults.Json(body, record.StatusCode)
            : ServiceResults.Created(record.Location, body);
    }

    private static bool IsValidKey(string key) =>
        key.Length is >= 16 and <= 100 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
