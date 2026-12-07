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
public sealed class MembershipAndOwnershipTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    [Fact]
    public async Task Owner_Can_List_Organization_Members_Without_Leaking_Other_Tenants()
    {
        _ = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        _ = await CreateMemberAsync("Complainant", _organizationBId);

        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/members");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var members = document.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, members.Length);
        Assert.Contains(members, m => m.GetProperty("role").GetString() == "Owner");
        Assert.DoesNotContain(members, m => m.GetProperty("role").GetString() == "Complainant");
    }

    [Fact]
    public async Task Owner_Can_Change_Member_Role_And_Audit_The_Change()
    {
        var member = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/members/{member.MembershipId}/role");
        request.Content = JsonContent.Create(new { role = "Complainant" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var membership = await db.OrganizationMemberships.SingleAsync(m => m.Id == member.MembershipId);
        Assert.Equal("Complainant", membership.Role);
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a =>
            a.OrganizationId == _organizationAId && a.TargetUserId == member.UserId &&
            a.EventType == "MembershipRoleChanged"));
    }

    [Fact]
    public async Task Administrator_Cannot_Grant_Administrator_Role()
    {
        var member = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var actorMembership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrganizationId == _organizationAId && m.UserId == _userId);
            actorMembership.Role = "OrganizationAdministrator";
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/members/{member.MembershipId}/role");
        request.Content = JsonContent.Create(new { role = "OrganizationAdministrator" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal("ComplaintHandler", (await verifyDb.OrganizationMemberships.SingleAsync(m => m.Id == member.MembershipId)).Role);
    }

    [Fact]
    public async Task Owner_Can_Deactivate_And_Reactivate_Membership()
    {
        var member = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var deactivate = AuthorizedRequest(HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{member.MembershipId}"))
        {
            var response = await Client.SendAsync(deactivate);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using (var memberRequest = AuthorizedRequestAs(member.UserId, HttpMethod.Get,
            $"/api/organizations/{_organizationAId}"))
        {
            var response = await Client.SendAsync(memberRequest);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using (var reactivate = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/members/{member.MembershipId}/reactivate"))
        {
            var response = await Client.SendAsync(reactivate);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using var restoredRequest = AuthorizedRequestAs(member.UserId, HttpMethod.Get,
            $"/api/organizations/{_organizationAId}");
        var restoredResponse = await Client.SendAsync(restoredRequest);
        Assert.Equal(HttpStatusCode.OK, restoredResponse.StatusCode);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.TargetUserId == member.UserId && a.EventType == "MembershipDeactivated"));
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.TargetUserId == member.UserId && a.EventType == "MembershipReactivated"));
    }

    [Fact]
    public async Task Owner_Cannot_Deactivate_Another_Owner_Through_Membership_Endpoint()
    {
        var secondOwner = await CreateMemberAsync("Owner", _organizationAId);
        using var request = AuthorizedRequest(HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{secondOwner.MembershipId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Owner_Cannot_Deactivate_Their_Own_Final_Owner_Membership()
    {
        using var request = AuthorizedRequest(HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{await GetOwnMembershipIdAsync()}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.True(await db.OrganizationMemberships.AnyAsync(m =>
            m.OrganizationId == _organizationAId && m.UserId == _userId && m.IsActive && m.Role == "Owner"));
    }

    [Fact]
    public async Task Owner_Cannot_Demote_Their_Own_Role_Through_Role_Endpoint()
    {
        var ownMembershipId = await GetOwnMembershipIdAsync();
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/members/{ownMembershipId}/role");
        request.Content = JsonContent.Create(new { role = "OrganizationAdministrator" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal("Owner", (await db.OrganizationMemberships.SingleAsync(m => m.Id == ownMembershipId)).Role);
    }

    [Fact]
    public async Task Owner_Can_Transfer_Ownership_Atomically()
    {
        var successor = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        using var request = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/ownership/transfer");
        request.Content = JsonContent.Create(new { targetMembershipId = successor.MembershipId });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var previousOwner = await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == _organizationAId && m.UserId == _userId);
        var newOwner = await db.OrganizationMemberships.SingleAsync(m => m.Id == successor.MembershipId);
        Assert.Equal("OrganizationAdministrator", previousOwner.Role);
        Assert.Equal("Owner", newOwner.Role);
        Assert.Equal(1, await db.OrganizationMemberships.CountAsync(m => m.OrganizationId == _organizationAId && m.IsActive && m.Role == "Owner"));
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.OrganizationId == _organizationAId &&
            a.EventType == "OrganizationOwnershipTransferred" && a.ActorUserId == _userId && a.TargetUserId == successor.UserId));
    }

    [Fact]
    public async Task Concurrent_Ownership_Transfers_Leave_Exactly_One_Active_Owner()
    {
        var firstCandidate = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        var secondCandidate = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var path = $"/api/organizations/{_organizationAId}/ownership/transfer";
        using var first = AuthorizedRequest(HttpMethod.Post, path);
        first.Content = JsonContent.Create(new { targetMembershipId = firstCandidate.MembershipId });
        using var second = AuthorizedRequest(HttpMethod.Post, path);
        second.Content = JsonContent.Create(new { targetMembershipId = secondCandidate.MembershipId });

        var outcomes = await Task.WhenAll(Client.SendAsync(first), Client.SendAsync(second));
        Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.Forbidden);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var owners = await db.OrganizationMemberships.Where(m =>
            m.OrganizationId == _organizationAId && m.IsActive && m.Role == "Owner").ToListAsync();
        var owner = Assert.Single(owners);
        Assert.Contains(owner.UserId, new[] { firstCandidate.UserId, secondCandidate.UserId });
    }

    [Fact]
    public async Task Concurrent_Ownership_Transfer_And_Deactivation_Preserve_An_Active_Owner()
    {
        var successor = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var path = $"/api/organizations/{_organizationAId}";
        using var transfer = AuthorizedRequest(HttpMethod.Post, path + "/ownership/transfer");
        transfer.Content = JsonContent.Create(new { targetMembershipId = successor.MembershipId });
        using var deactivate = AuthorizedRequest(HttpMethod.Delete, path + $"/members/{successor.MembershipId}");

        var outcomes = await Task.WhenAll(Client.SendAsync(transfer), Client.SendAsync(deactivate));
        Assert.True(outcomes[0].StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound);
        Assert.True(outcomes[1].StatusCode is HttpStatusCode.NoContent or HttpStatusCode.Forbidden);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var owners = await db.OrganizationMemberships.Where(m =>
            m.OrganizationId == _organizationAId && m.IsActive && m.Role == "Owner").ToListAsync();
        Assert.Single(owners);
    }

    [Fact]
    public async Task Administrator_Cannot_Transfer_Ownership()
    {
        var successor = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var actorMembership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrganizationId == _organizationAId && m.UserId == _userId);
            actorMembership.Role = "OrganizationAdministrator";
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/ownership/transfer");
        request.Content = JsonContent.Create(new { targetMembershipId = successor.MembershipId });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Membership_Management_Cannot_Target_Membership_From_Another_Organization()
    {
        var foreignMember = await CreateMemberAsync("ComplaintHandler", _organizationBId);
        using var request = AuthorizedRequest(HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{foreignMember.MembershipId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Server_Rejects_Role_Changes_And_Deactivation_Aimed_At_The_Owner()
    {
        var administrator = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        int ownerMembershipId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            ownerMembershipId = await db.OrganizationMemberships
                .Where(m => m.OrganizationId == _organizationAId && m.UserId == _userId)
                .Select(m => m.Id).SingleAsync();
        }
        var path = $"/api/organizations/{_organizationAId}/members/{ownerMembershipId}";

        foreach (var actorId in new[] { _userId, administrator.UserId })
        {
            using var change = AuthorizedRequestAs(actorId, HttpMethod.Patch, path + "/role");
            change.Content = JsonContent.Create(new { role = "ComplaintHandler" });
            using var changed = await Client.SendAsync(change);
            Assert.False(changed.IsSuccessStatusCode);

            using var delete = AuthorizedRequestAs(actorId, HttpMethod.Delete, path);
            using var deleted = await Client.SendAsync(delete);
            Assert.Equal(HttpStatusCode.Forbidden, deleted.StatusCode);
        }
    }
}
