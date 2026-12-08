using System.Net;
using ComplaintManagement.Application.Services.Platform;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

/// <summary>Shared setup for the platform administration tests.</summary>
public abstract class PlatformTestBase(SqlServerFixture sqlServer) : NotificationTestBase(sqlServer)
{
    protected async Task<(int Id, string Email)> CreateAdminAsync(bool verified = true)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var email = $"admin-{Guid.NewGuid():N}@example.invalid";
        var user = new User
        {
            UserName = email, Email = email, FullName = "Platform Test Admin", EmailConfirmed = verified,
            IsActive = true, IsPlatformAccount = true
        };
        Assert.True((await users.CreateAsync(user, AccountPassword)).Succeeded);
        await PlatformAdminAccounts.GrantAsync(db, user.Id, Ct);
        await db.SaveChangesAsync(Ct);
        await AcceptPlatformTermsAsync(user.Id);
        return (user.Id, email);
    }

    /// <summary>An administrator's change, with its reason.</summary>
    protected Task ActAsync(int adminId, string path, string reason = "Requested by support",
        HttpStatusCode expected = HttpStatusCode.NoContent) =>
        ReadAsync(adminId, HttpMethod.Post, "/api/admin/" + path, new { reason }, expected);

    protected Task<User> UserAsync(int userId) => Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, Ct));
}
