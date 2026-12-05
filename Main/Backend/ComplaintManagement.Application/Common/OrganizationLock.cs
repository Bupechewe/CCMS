using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Common;

public static class OrganizationLock
{
    public static Task<Organization?> LockOrganizationAsync(
        this IApplicationDbContext db, int organizationId, CancellationToken ct) =>
        db.Organizations
            .FromSql($"SELECT * FROM [Organizations] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {organizationId}")
            .SingleOrDefaultAsync(ct);
}
