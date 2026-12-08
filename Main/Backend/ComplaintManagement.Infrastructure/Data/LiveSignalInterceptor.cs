using System.Data.Common;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ComplaintManagement.Infrastructure.Data;

/// <summary>
/// Watches what one DbContext saves and publishes live signals only once it is committed, so every write
/// path (requests and background jobs) is covered and nothing is announced that was rolled back.
/// Set-based updates bypass change tracking; their callers publish for themselves.
/// </summary>
internal sealed class LiveSignalInterceptor(ILiveSignals signals)
    : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private readonly List<Pending> _saving = [];
    private readonly HashSet<int> _inboxes = [];
    private readonly HashSet<ComplaintChange> _complaints = [];
    private readonly HashSet<int> _access = [];

    // Entities are read after saving, when database-generated ids are known.
    private sealed record Pending(object Entity, int? FormerAssigneeUserId);

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Saved(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Saved(eventData.Context);
        return result;
    }

    public void SaveChangesFailed(DbContextErrorEventData eventData) => _saving.Clear();

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _saving.Clear();
        return Task.CompletedTask;
    }

    public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        Discard();
        return result;
    }

    public ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        Discard();
        return ValueTask.FromResult(result);
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Flush();

    public Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Flush();
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Discard();

    public Task TransactionRolledBackAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Discard();
        return Task.CompletedTask;
    }

    private void Collect(DbContext? context)
    {
        _saving.Clear();
        if (context is null) return;
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            switch (entry.Entity)
            {
                case Complaint:
                    _saving.Add(new Pending(entry.Entity, FormerAssignee(entry)));
                    break;
                case InAppNotification or ComplaintMessage or ComplaintAttachment or ComplaintSla
                    or ComplaintSlaEscalation or OrganizationMembership or User or Organization:
                    _saving.Add(new Pending(entry.Entity, null));
                    break;
            }
        }
    }

    private static int? FormerAssignee(EntityEntry entry)
    {
        if (entry.State != EntityState.Modified) return null;
        var property = entry.Property(nameof(Complaint.AssignedToUserId));
        return property.IsModified ? (int?)property.OriginalValue : null;
    }

    private void Saved(DbContext? context)
    {
        foreach (var (entity, formerAssignee) in _saving)
        {
            switch (entity)
            {
                case InAppNotification n: _inboxes.Add(n.RecipientUserId); break;
                case Complaint c: Add(c.OrganizationId, c.Id, formerAssignee); break;
                case ComplaintMessage m: Add(m.OrganizationId, m.ComplaintId, null); break;
                case ComplaintAttachment a: Add(a.OrganizationId, a.ComplaintId, null); break;
                case ComplaintSla s: Add(s.OrganizationId, s.ComplaintId, null); break;
                case ComplaintSlaEscalation e: Add(e.OrganizationId, e.ComplaintId, null); break;
                case OrganizationMembership membership: _access.Add(membership.UserId); break;
                case User user: _access.Add(user.Id); break;
                // A deactivated organization affects everyone connected to it.
                case Organization: _access.Add(0); break;
            }
        }
        _saving.Clear();

        if (context?.Database.CurrentTransaction is null) Flush();
    }

    private void Add(int organizationId, int complaintId, int? formerAssignee) =>
        _complaints.Add(new ComplaintChange(organizationId, complaintId, formerAssignee));

    private void Flush()
    {
        if (_inboxes.Count + _complaints.Count + _access.Count == 0) return;
        var batch = new LiveSignalBatch([.. _inboxes], [.. _complaints], [.. _access]);
        Discard();
        signals.Publish(batch);
    }

    private void Discard()
    {
        _inboxes.Clear();
        _complaints.Clear();
        _access.Clear();
    }
}
