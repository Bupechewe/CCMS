using ComplaintManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Data;

internal static class OrganizationLock
{
    internal static Task<Organization?> LockOrganizationAsync(
        this ComplaintDbContext db, int organizationId, CancellationToken ct) =>
        db.Organizations
            .FromSqlInterpolated($"SELECT * FROM [Organizations] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {organizationId}")
            .SingleOrDefaultAsync(ct);
}
