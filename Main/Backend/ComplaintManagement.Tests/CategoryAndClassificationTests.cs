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
public sealed class CategoryAndClassificationTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    [Fact]
    public async Task BE10_Category_And_Department_Management()
    {
        var categoryUrl = $"/api/organizations/{_organizationAId}/categories";
        var departmentUrl = $"/api/organizations/{_organizationAId}/departments";

        using var createCategory = AuthorizedRequest(HttpMethod.Post, categoryUrl);
        createCategory.Content = JsonContent.Create(new
        {
            name = "Academic Services",
            code = "ACADEMIC",
            description = "Academic complaints"
        });

        using var categoryResponse = await Client.SendAsync(createCategory);
        Assert.Equal(HttpStatusCode.Created, categoryResponse.StatusCode);

        using var categoryJson = JsonDocument.Parse(
            await categoryResponse.Content.ReadAsStringAsync());
        var categoryId = categoryJson.RootElement.GetProperty("id").GetInt32();

        using var createDepartment = AuthorizedRequest(HttpMethod.Post, departmentUrl);
        createDepartment.Content = JsonContent.Create(new
        {
            name = "Student Affairs",
            code = "STUDENT_AFFAIRS",
            description = "Student support"
        });

        using var departmentResponse = await Client.SendAsync(createDepartment);
        Assert.Equal(HttpStatusCode.Created, departmentResponse.StatusCode);

        using var departmentJson = JsonDocument.Parse(
            await departmentResponse.Content.ReadAsStringAsync());
        var departmentId = departmentJson.RootElement.GetProperty("id").GetInt32();

        using var duplicate = AuthorizedRequest(HttpMethod.Post, categoryUrl);
        duplicate.Content = JsonContent.Create(new
        {
            name = "Duplicate Academic",
            code = "ACADEMIC"
        });

        using var duplicateResponse = await Client.SendAsync(duplicate);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        using var unauthorized = AuthorizedRequest(
            HttpMethod.Get, $"/api/organizations/{_organizationBId}/categories");
        using var unauthorizedResponse = await Client.SendAsync(unauthorized);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedResponse.StatusCode);

        using var publicCategories = await Client.GetAsync(
            $"/api/public/organizations/{_organizationASlug}/categories");
        Assert.Equal(HttpStatusCode.OK, publicCategories.StatusCode);

        using var publicJson = JsonDocument.Parse(
            await publicCategories.Content.ReadAsStringAsync());
        Assert.Contains(
            publicJson.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == categoryId);

        using var deactivate = AuthorizedRequest(
            HttpMethod.Put, $"{departmentUrl}/{departmentId}");
        deactivate.Content = JsonContent.Create(new
        {
            name = "Student Affairs",
            code = "STUDENT_AFFAIRS",
            isActive = false
        });

        using var deactivateResponse = await Client.SendAsync(deactivate);
        Assert.Equal(HttpStatusCode.OK, deactivateResponse.StatusCode);

        using var publicDepartments = await Client.GetAsync(
            $"/api/public/organizations/{_organizationASlug}/departments");
        Assert.Equal(HttpStatusCode.OK, publicDepartments.StatusCode);

        using var departmentList = JsonDocument.Parse(
            await publicDepartments.Content.ReadAsStringAsync());
        Assert.Empty(departmentList.RootElement.GetProperty("items").EnumerateArray());

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a =>
            a.OrganizationId == _organizationAId &&
            a.EventType == "ComplaintCategoryCreated"));

        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a =>
            a.OrganizationId == _organizationAId &&
            a.EventType == "OrganizationDepartmentUpdated"));
    }

    [Fact]
    public async Task BE10_Intake_Validates_Category_And_Department_Selections()
    {
        int categoryId;
        int departmentId;
        int otherCategoryId;
        int inactiveCategoryId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var category = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Services",
                Code = "SERVICES"
            };
            var department = new OrganizationDepartment
            {
                OrganizationId = _organizationAId,
                Name = "Support",
                Code = "SUPPORT"
            };
            var otherCategory = new ComplaintCategory
            {
                OrganizationId = _organizationBId,
                Name = "Other Tenant",
                Code = "OTHER"
            };
            var inactiveCategory = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Inactive",
                Code = "INACTIVE",
                IsActive = false
            };

            db.ComplaintCategories.AddRange(
                category, otherCategory, inactiveCategory);
            db.OrganizationDepartments.Add(department);
            await db.SaveChangesAsync();

            categoryId = category.Id;
            departmentId = department.Id;
            otherCategoryId = otherCategory.Id;
            inactiveCategoryId = inactiveCategory.Id;
        }

        var url = $"/api/public/organizations/{_organizationASlug}/complaints";

        using (var valid = AuthorizedRequest(HttpMethod.Post, url))
        {
            valid.Content = JsonContent.Create(new
            {
                acceptedTerms = "platform:1", subject = "Category selection",
                description = "Configuration integration test",
                categoryId,
                departmentId
            });

            using var response = await Client.SendAsync(valid);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        using (var crossTenant = AuthorizedRequest(HttpMethod.Post, url))
        {
            crossTenant.Content = JsonContent.Create(new
            {
                subject = "Invalid category",
                description = "Cross-tenant test",
                categoryId = otherCategoryId,
                departmentId
            });

            using var response = await Client.SendAsync(crossTenant);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var inactive = AuthorizedRequest(HttpMethod.Post, url))
        {
            inactive.Content = JsonContent.Create(new
            {
                subject = "Inactive category",
                description = "Inactive configuration test",
                categoryId = inactiveCategoryId,
                departmentId
            });

            using var response = await Client.SendAsync(inactive);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var verificationScope = Factory.Services.CreateScope();
        var verifyDb = verificationScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        Assert.True(await verifyDb.Complaints.AnyAsync(c =>
            c.OrganizationId == _organizationAId &&
            c.Subject == "Category selection" &&
            c.CategoryId == categoryId &&
            c.DepartmentId == departmentId));
    }

    [Fact]
    public async Task BE10_Reclassification_Records_Previous_And_New_Values()
    {
        int categoryId;
        int departmentId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var category = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Academic",
                Code = "ACADEMIC"
            };

            var department = new OrganizationDepartment
            {
                OrganizationId = _organizationAId,
                Name = "Student Affairs",
                Code = "STUDENT_AFFAIRS"
            };

            db.ComplaintCategories.Add(category);
            db.OrganizationDepartments.Add(department);
            await db.SaveChangesAsync();

            categoryId = category.Id;
            departmentId = department.Id;
        }

        var url =
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/classification";

        using var request = AuthorizedRequest(HttpMethod.Put, url);
        request.Content = JsonContent.Create(new
        {
            categoryId,
            departmentId,
            expectedCategoryId = (int?)null,
            expectedDepartmentId = (int?)null
        });

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using (var staleRequest = AuthorizedRequest(HttpMethod.Put, url))
        {
            staleRequest.Content = JsonContent.Create(new
            {
                categoryId = (int?)null,
                departmentId = (int?)null,
                expectedCategoryId = (int?)null,
                expectedDepartmentId = (int?)null
            });

            using var staleResponse = await Client.SendAsync(staleRequest);
            Assert.Equal(HttpStatusCode.Conflict, staleResponse.StatusCode);
        }

        using var scope2 = Factory.Services.CreateScope();
        var verifyDb = scope2.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        var complaint = await verifyDb.Complaints.AsNoTracking()
            .SingleAsync(c => c.Id == _complaintAId);

        Assert.Equal(categoryId, complaint.CategoryId);
        Assert.Equal(departmentId, complaint.DepartmentId);

        var history = await verifyDb.ComplaintClassificationHistory
            .AsNoTracking()
            .SingleAsync(h =>
                h.OrganizationId == _organizationAId &&
                h.ComplaintId == _complaintAId);

        Assert.Null(history.PreviousCategoryId);
        Assert.Null(history.PreviousDepartmentId);
        Assert.Equal(categoryId, history.NewCategoryId);
        Assert.Equal(departmentId, history.NewDepartmentId);
        Assert.Equal(_userId, history.ChangedByUserId);

        Assert.True(await verifyDb.OrganizationAuditEvents.AnyAsync(e =>
            e.OrganizationId == _organizationAId &&
            e.EventType == "ComplaintClassificationChanged"));

        using var activity = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/activity");

        using var activityResponse = await Client.SendAsync(activity);
        Assert.Equal(HttpStatusCode.OK, activityResponse.StatusCode);

        var activityBody = await activityResponse.Content.ReadAsStringAsync();
        Assert.Contains("ClassificationChanged", activityBody);
    }

    [Fact]
    public async Task BE10_Reclassification_Rejects_Unauthorized_And_Invalid_Selections()
    {
        int foreignCategoryId;
        int inactiveCategoryId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var foreign = new ComplaintCategory
            {
                OrganizationId = _organizationBId,
                Name = "Foreign",
                Code = "FOREIGN"
            };

            var inactive = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Inactive",
                Code = "INACTIVE",
                IsActive = false
            };

            db.ComplaintCategories.AddRange(foreign, inactive);
            await db.SaveChangesAsync();

            foreignCategoryId = foreign.Id;
            inactiveCategoryId = inactive.Id;
        }

        var url =
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/classification";

        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        using (var denied = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Put, url))
        {
            denied.Content = JsonContent.Create(new
            {
                categoryId = (int?)null,
                departmentId = (int?)null,
                expectedCategoryId = (int?)null,
                expectedDepartmentId = (int?)null
            });

            using var response = await Client.SendAsync(denied);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        foreach (var invalidId in new[] { foreignCategoryId, inactiveCategoryId })
        {
            using var request = AuthorizedRequest(HttpMethod.Put, url);
            request.Content = JsonContent.Create(new
            {
                categoryId = invalidId,
                departmentId = (int?)null,
                expectedCategoryId = (int?)null,
                expectedDepartmentId = (int?)null
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var scope2 = Factory.Services.CreateScope();
        var verifyDb = scope2.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        Assert.False(await verifyDb.ComplaintClassificationHistory.AnyAsync(
            h => h.ComplaintId == _complaintAId &&
                 h.OrganizationId == _organizationAId));
    }

    [Fact]
    public async Task BE10_Database_Rejects_Cross_Tenant_Configuration()
    {
        int otherCategoryId;
        int otherDepartmentId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var category = new ComplaintCategory
            {
                OrganizationId = _organizationBId,
                Name = "Foreign Category",
                Code = "FOREIGN_CATEGORY"
            };

            var department = new OrganizationDepartment
            {
                OrganizationId = _organizationBId,
                Name = "Foreign Department",
                Code = "FOREIGN_DEPARTMENT"
            };

            db.ComplaintCategories.Add(category);
            db.OrganizationDepartments.Add(department);
            await db.SaveChangesAsync();

            otherCategoryId = category.Id;
            otherDepartmentId = department.Id;
        }

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            db.Complaints.Add(new Complaint
            {
                OrganizationId = _organizationAId,
                CategoryId = otherCategoryId,
                Subject = "Invalid category relationship",
                Description = "Must fail at database level"
            });

            await Assert.ThrowsAsync<DbUpdateException>(
                () => db.SaveChangesAsync());
        }

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            db.Complaints.Add(new Complaint
            {
                OrganizationId = _organizationAId,
                DepartmentId = otherDepartmentId,
                Subject = "Invalid department relationship",
                Description = "Must fail at database level"
            });

            await Assert.ThrowsAsync<DbUpdateException>(
                () => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task OrganizationAdministration_ProfileChangesReachOnlyTheCorrectPublicPortal()
    {
        var admin = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var profilePath = $"/api/organizations/{_organizationAId}/profile";
        var portalPath = $"/api/public/organizations/{_organizationASlug}/submission-options";
        var changes = new
        {
            name = " Updated Tenant A ",
            description = " How to reach the complaints office ",
            website = "https://example.invalid/help",
            publicContactEmail = "help@example.invalid"
        };

        using var initial = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequest(HttpMethod.Get, profilePath));
        Assert.Equal("Tenant A", initial.RootElement.GetProperty("name").GetString());
        using var denied = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Put, profilePath), changes);
        using var crossTenant = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationBId}/profile"), changes);
        using var invalidSite = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequest(HttpMethod.Put, profilePath), changes with { website = "javascript:alert(1)" });
        using var invalidContact = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequest(HttpMethod.Put, profilePath), changes with { publicContactEmail = "Contact <help@example.invalid>" });

        using var saved = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(admin.UserId, HttpMethod.Put, profilePath), changes);
        Assert.Equal(_organizationASlug, saved.RootElement.GetProperty("slug").GetString());
        Assert.Equal("Updated Tenant A", saved.RootElement.GetProperty("name").GetString());

        using var portal = await SendAdministrationRequest(HttpStatusCode.OK, new HttpRequestMessage(HttpMethod.Get, portalPath));
        Assert.Equal("Updated Tenant A", portal.RootElement.GetProperty("name").GetString());
        Assert.Equal("How to reach the complaints office", portal.RootElement.GetProperty("description").GetString());
        Assert.Equal(changes.website, portal.RootElement.GetProperty("website").GetString());
        Assert.Equal(changes.publicContactEmail, portal.RootElement.GetProperty("publicContactEmail").GetString());
        Assert.True(portal.RootElement.GetProperty("allowRegisteredSubmissions").GetBoolean());
        Assert.False(portal.RootElement.GetProperty("allowGuestSubmissions").GetBoolean());

        using var otherPortal = await SendAdministrationRequest(HttpStatusCode.OK, new HttpRequestMessage(HttpMethod.Get,
            $"/api/public/organizations/{_organizationBSlug}/submission-options"));
        Assert.Equal("Tenant B", otherPortal.RootElement.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, otherPortal.RootElement.GetProperty("description").ValueKind);
        using var memberships = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequest(HttpMethod.Get, "/api/organizations"));
        Assert.Equal("Updated Tenant A", Assert.Single(memberships.RootElement.EnumerateArray()).GetProperty("name").GetString());

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var audit = await db.OrganizationAuditEvents.SingleAsync(e => e.EventType == "OrganizationProfileUpdated");
        Assert.Equal(admin.UserId, audit.ActorUserId);
        Assert.Equal(_organizationAId, audit.OrganizationId);
    }

    [Fact]
    public async Task OrganizationAdministration_PriorityOptionsPreserveIntakeAndExistingCases()
    {
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var complainant = await CreateMemberAsync("Complainant", _organizationAId);
        var otherOwner = await CreateMemberAsync("Owner", _organizationBId);
        var configuration = $"/api/organizations/{_organizationAId}/priority-options";
        var casePriority = $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority";
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var existing = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
            existing.AssignedToUserId = handler.UserId;
            existing.Priority = "Low";
            await db.SaveChangesAsync();
        }

        using var defaults = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Get, configuration));
        Assert.Equal(4, defaults.RootElement.GetArrayLength());
        Assert.All(defaults.RootElement.EnumerateArray(), option => Assert.True(option.GetProperty("isActive").GetBoolean()));

        var options = new[]
        {
            new { priority = "Low", label = "Routine", description = "", displayOrder = 4, isActive = false },
            new { priority = "Normal", label = "Standard", description = "", displayOrder = 3, isActive = true },
            new { priority = "High", label = "Time sensitive", description = "Address promptly", displayOrder = 1, isActive = true },
            new { priority = "Urgent", label = "Critical", description = "", displayOrder = 2, isActive = true }
        };
        using var handlerDenied = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Put, configuration), options);
        using var complainantDenied = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(complainant.UserId, HttpMethod.Get, configuration));
        using var crossTenant = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(otherOwner.UserId, HttpMethod.Put, configuration), options);

        var invalid = options.Select(option => option.priority == "Normal" ? option with { isActive = false } : option);
        using var normalRequired = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequest(HttpMethod.Put, configuration), invalid);
        using var saved = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequest(HttpMethod.Put, configuration), options);
        Assert.Equal("Time sensitive", saved.RootElement[0].GetProperty("label").GetString());

        using var visible = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Get, configuration));
        Assert.Equal("Address promptly", visible.RootElement[0].GetProperty("description").GetString());
        Assert.False(visible.RootElement[3].GetProperty("isActive").GetBoolean());
        using var otherOptions = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(otherOwner.UserId, HttpMethod.Get, $"/api/organizations/{_organizationBId}/priority-options"));
        Assert.Equal("Low", otherOptions.RootElement[0].GetProperty("label").GetString());
        Assert.True(otherOptions.RootElement[0].GetProperty("isActive").GetBoolean());

        using var historical = await SendAdministrationRequest(HttpStatusCode.OK, AuthorizedRequestAs(handler.UserId,
            HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}"));
        Assert.Equal("Low", historical.RootElement.GetProperty("priority").GetString());
        using var promoted = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Patch, casePriority), new { priority = "High" });
        using var disabled = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Patch, casePriority), new { priority = "Low" });

        using var intake = await SendAdministrationRequest(HttpStatusCode.Created, AuthorizedRequestAs(complainant.UserId,
            HttpMethod.Post, $"/api/public/organizations/{_organizationASlug}/complaints"),
            new { acceptedTerms = "platform:1", subject = "Priority defaults", description = "Intake uses the standard level." });
        var reference = intake.RootElement.GetProperty("reference").GetString();
        using var readScope = Factory.Services.CreateScope();
        var readDb = readScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal("Normal", await readDb.Complaints.Where(c => c.PublicReference == reference).Select(c => c.Priority).SingleAsync());
        Assert.Equal("High", await readDb.Complaints.Where(c => c.Id == _complaintAId).Select(c => c.Priority).SingleAsync());
        var history = await readDb.ComplaintPriorityHistory.SingleAsync(h => h.ComplaintId == _complaintAId);
        Assert.Equal("Low", history.PreviousPriority);
        Assert.Equal("High", history.NewPriority);
        Assert.True(await readDb.OrganizationAuditEvents.AnyAsync(e =>
            e.EventType == "OrganizationPriorityOptionsUpdated" && e.OrganizationId == _organizationAId));
    }

    [Fact]
    public async Task Owner_Can_Change_Priority_And_History_Is_Recorded()
    {
        using (var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority"))
        {
            request.Content = JsonContent.Create(new { priority = "urgent", reason = "Service outage" });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(request)).StatusCode);
        }

        using (var historyRequest = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority-history"))
        {
            var response = await Client.SendAsync(historyRequest);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("Normal", body);
            Assert.Contains("Urgent", body);
            Assert.Contains("Service outage", body);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal("Urgent", (await db.Complaints.SingleAsync(c => c.Id == _complaintAId)).Priority);
        Assert.Single(await db.ComplaintPriorityHistory.Where(h => h.ComplaintId == _complaintAId).ToListAsync());
    }

    [Fact]
    public async Task Invalid_Complaint_Priority_Is_Rejected()
    {
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority");
        request.Content = JsonContent.Create(new { priority = "Emergency" });
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.SendAsync(request)).StatusCode);
    }
}
