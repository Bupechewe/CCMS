using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Data;
using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class AuditLogTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    [Fact]
    public async Task Audit_Owner_Can_Read_Only_Own_Organization_Events()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            db.OrganizationAuditEvents.AddRange(
                new OrganizationAuditEvent
                {
                    OrganizationId = _organizationAId,
                    ActorUserId = _userId,
                    EventType = "AuditTestA",
                    OccurredAt = DateTime.UtcNow
                },
                new OrganizationAuditEvent
                {
                    OrganizationId = _organizationBId,
                    ActorUserId = _userId,
                    EventType = "AuditTestB",
                    OccurredAt = DateTime.UtcNow
                });

            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/audit-events");

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var items = json.RootElement.GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(
            "AuditTestA",
            items[0].GetProperty("eventType").GetString());
        Assert.Equal(
            1,
            json.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Audit_Rejects_Cross_Tenant_Access()
    {
        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/audit-events");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Audit_Rejects_Handler_Without_ViewAuditLog_Permission()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var membership = await db.OrganizationMemberships.SingleAsync(
                m => m.OrganizationId == _organizationAId &&
                     m.UserId == _userId);

            membership.Role = "ComplaintHandler";
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/audit-events");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
