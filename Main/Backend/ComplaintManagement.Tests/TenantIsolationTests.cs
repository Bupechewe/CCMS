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
public sealed class TenantIsolationTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    [Fact]
    public async Task NonMember_Cannot_List_Another_Organizations_Complaints()
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationBId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Member_Cannot_Read_Another_Tenants_Complaint_By_Changing_Complaint_Id()
    {
        using var request = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintBId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task NonMember_Cannot_Create_Complaint_In_Another_Organization()
    {
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationBId}/complaints");
        request.Content = JsonContent.Create(new { subject = "Unauthorized complaint", description = "This must not be stored in tenant B." });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.False(await db.Complaints.AnyAsync(c => c.OrganizationId == _organizationBId && c.Subject == "Unauthorized complaint"));
    }

    [Fact]
    public async Task Member_Cannot_Update_Another_Tenants_Complaint()
    {
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintBId}/status");
        request.Content = JsonContent.Create(new { status = "Resolved" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var otherTenantComplaint = await db.Complaints.SingleAsync(c => c.Id == _complaintBId);
        Assert.Equal("Submitted", otherTenantComplaint.Status);
    }

    [Fact]
    public async Task Inactive_Membership_Cannot_Access_Organization()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var membership = await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == _organizationAId && m.UserId == _userId);
            membership.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Inactive_Organization_Cannot_Be_Accessed()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var organization = await db.Organizations.SingleAsync(o => o.Id == _organizationAId);
            organization.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Deactivated_User_Cannot_Use_An_Old_Access_Token()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _userId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_User_Cannot_List_Complaints()
    {
        var response = await Client.GetAsync($"/api/organizations/{_organizationAId}/complaints");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task NonMember_Cannot_Get_Another_Organizations_Details()
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationBId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
