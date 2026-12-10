using System.Net;
using System.Reflection;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class PlatformOverviewTests(SqlServerFixture sqlServer) : PlatformTestBase(sqlServer)
{
    private static readonly string[] Fields =
        ["activeAccounts", "platformAdministrators", "suspendedAccounts", "suspendedOrganizations", "totalAccounts", "totalOrganizations"];

    private async Task<Dictionary<string, int>> OverviewAsync(int adminId)
    {
        var body = await ReadAsync(adminId, HttpMethod.Get, "/api/admin/overview");
        return body.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
    }

    [Fact]
    public async Task TheOverview_CountsAccountsOrganizationsAndAdministrators()
    {
        var (adminId, _) = await CreateAdminAsync();
        var before = await OverviewAsync(adminId);

        await CreateAccountAsync();
        await CreateAccountAsync();
        var (suspendedId, _) = await CreateAccountAsync();
        var (deactivatedId, _) = await CreateAccountAsync();
        var (deletedId, _) = await CreateAccountAsync();
        await CreateAdminAsync();
        await Db(async db =>
        {
            (await db.Users.SingleAsync(u => u.Id == suspendedId, Ct)).SuspendedAt = DateTime.UtcNow;
            (await db.Users.SingleAsync(u => u.Id == deactivatedId, Ct)).IsActive = false;
            (await db.Users.SingleAsync(u => u.Id == deletedId, Ct)).AnonymizedAt = DateTime.UtcNow;
            db.Organizations.AddRange(
                new Organization { Name = "Overview One", Slug = $"overview-1-{Guid.NewGuid():N}", IsActive = true },
                new Organization { Name = "Overview Two", Slug = $"overview-2-{Guid.NewGuid():N}", IsActive = true },
                new Organization { Name = "Overview Three", Slug = $"overview-3-{Guid.NewGuid():N}", IsActive = true, SuspendedAt = DateTime.UtcNow });
            return await db.SaveChangesAsync(Ct);
        });

        var after = await OverviewAsync(adminId);

        // Two active accounts and the new administrator are active; the suspended and deactivated ones are not, and the deleted account is not counted at all.
        Assert.Equal(5, after["totalAccounts"] - before["totalAccounts"]);
        Assert.Equal(3, after["activeAccounts"] - before["activeAccounts"]);
        Assert.Equal(1, after["suspendedAccounts"] - before["suspendedAccounts"]);
        Assert.Equal(3, after["totalOrganizations"] - before["totalOrganizations"]);
        Assert.Equal(1, after["suspendedOrganizations"] - before["suspendedOrganizations"]);
        Assert.Equal(1, after["platformAdministrators"] - before["platformAdministrators"]);
        Assert.True(after["platformAdministrators"] >= 2);
    }

    [Fact]
    public async Task TheOverview_IsRefusedForOwnersUsersAndVisitors()
    {
        var (plainUser, _) = await CreateAccountAsync();
        await ReadAsync(plainUser, HttpMethod.Get, "/api/admin/overview", expected: HttpStatusCode.Forbidden);
        await ReadAsync(_userId, HttpMethod.Get, "/api/admin/overview", expected: HttpStatusCode.Forbidden);
        using var anonymous = await Client.GetAsync("/api/admin/overview", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task TheOverview_NeverCarriesComplaintData()
    {
        var (adminId, _) = await CreateAdminAsync();
        var reference = await ArrangeComplaintAsync(null);
        await Db(async db =>
        {
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId, Ct);
            complaint.Subject = "SENTINEL-SUBJECT";
            complaint.Description = "SENTINEL-DESCRIPTION";
            return await db.SaveChangesAsync(Ct);
        });

        var body = await ReadAsync(adminId, HttpMethod.Get, "/api/admin/overview");

        // Exactly six whole numbers and nothing else.
        Assert.Equal(Fields, body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.All(body.EnumerateObject(), p => Assert.Equal(System.Text.Json.JsonValueKind.Number, p.Value.ValueKind));
        var text = body.GetRawText();
        Assert.DoesNotContain("SENTINEL", text);
        Assert.DoesNotContain(reference, text);

        // The result type can only hold counts, and the service has no way to reach the complaint tables.
        Assert.All(typeof(AdminOverview).GetProperties(), p => Assert.Equal(typeof(int), p.PropertyType));
        var service = typeof(ComplaintManagement.Application.Services.Platform.PlatformQueryService);
        var overview = service.GetMethod("OverviewAsync", BindingFlags.Public | BindingFlags.Instance)!;
        var il = overview.GetMethodBody()!.GetILAsByteArray()!;
        Assert.NotEmpty(il);
        var source = File.ReadAllText(FindFile("ComplaintManagement.Application", "Services", "Platform", "PlatformQueryService.cs"));
        var start = source.IndexOf("Task<ServiceResult> OverviewAsync(CancellationToken ct)\n    {", StringComparison.Ordinal);
        if (start < 0) start = source.IndexOf("Task<ServiceResult> OverviewAsync(CancellationToken ct)\r\n    {", StringComparison.Ordinal);
        Assert.True(start >= 0, "The overview method was not found.");
        var end = source.IndexOf("public async Task<AdminEmailHealth>", start, StringComparison.Ordinal);
        var method = source[start..end];
        Assert.DoesNotContain("Complaint", method);
        Assert.DoesNotContain("Message", method);
        Assert.DoesNotContain("Attachment", method);
    }

    private static string FindFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(string.Join('/', parts));
    }
}
