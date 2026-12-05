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
public sealed class AccountRecoveryTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    [Fact]
    public async Task VerificationResend_RecoversFailedRegistrationWithoutRevealingAccountStatus()
    {
        const string email = "verification-recipient@example.invalid";
        const string password = "FreshAccess!2026";
        const string resendPath = "/api/auth/resend-verification";
        _emailService.FailNextSends = 1;
        using var registration = await Client.PostAsJsonAsync("/api/auth/register",
            new { fullName = "Test Recipient", email, password, confirmPassword = password });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, registration.StatusCode);
        var registrationError = await registration.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("verification_email_unavailable", registrationError.GetProperty("code").GetString());

        using var unverifiedLogin = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.Forbidden, unverifiedLogin.StatusCode);
        using var unknown = await Client.PostAsJsonAsync(resendPath, new { email = "missing-recipient@example.invalid" });
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Equal(0, _emailService.SuccessfulSendCount);

        using var resend = await Client.PostAsJsonAsync(resendPath, new { email });
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);
        var genericResponse = await unknown.Content.ReadAsStringAsync();
        Assert.Equal(genericResponse, await resend.Content.ReadAsStringAsync());
        Assert.Equal(1, _emailService.SuccessfulSendCount);
        Assert.Equal(email, _emailService.LastRecipient);

        var html = WebUtility.HtmlDecode(_emailService.LastHtmlBody);
        var verificationLink = Regex.Match(html, "href=\"([^\"]+)\"").Groups[1].Value;
        var uri = new Uri(verificationLink);
        Assert.Equal("https", uri.Scheme);
        Assert.Equal("example.invalid", uri.Host);
        Assert.Equal("/verify-email", uri.AbsolutePath);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        using var confirmed = await Client.PostAsJsonAsync("/api/auth/confirm-email",
            new { userId = query["userId"].ToString(), token = query["token"].ToString() });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        // Accounts imported before session versioning may have no security stamp.
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var imported = await db.Users.SingleAsync(u => u.Email == email);
            imported.SecurityStamp = null;
            await db.SaveChangesAsync();
        }

        using var verifiedLogin = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, verifiedLogin.StatusCode);
        var credentials = await verifiedLogin.Content.ReadFromJsonAsync<JsonElement>();
        using var context = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        context.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", credentials.GetProperty("accessToken").GetString());
        using var contextResponse = await Client.SendAsync(context);
        Assert.Equal(HttpStatusCode.OK, contextResponse.StatusCode);
        var account = await contextResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(account.GetProperty("memberships").EnumerateArray());

        using var alreadyVerified = await Client.PostAsJsonAsync(resendPath, new { email });
        Assert.Equal(genericResponse, await alreadyVerified.Content.ReadAsStringAsync());
        Assert.Equal(1, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task PasswordRecovery_ForgotPassword_DoesNotRevealAccountExistence()
    {
        var email = $"recovery-{Guid.NewGuid():N}@example.invalid";
        var unknownEmail = $"unknown-{Guid.NewGuid():N}@example.invalid";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<
                Microsoft.AspNetCore.Identity.UserManager<User>>();

            var user = new User
            {
                UserName = email,
                Email = email,
                FullName = "Recovery Test User",
                EmailConfirmed = true,
                IsActive = true
            };

            var created = await userManager.CreateAsync(
                user, "OriginalPass!2026");

            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        using var unknownResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email = unknownEmail });

        Assert.Equal(HttpStatusCode.OK, unknownResponse.StatusCode);
        Assert.Equal(0, _emailService.SuccessfulSendCount);

        var unknownBody = await unknownResponse.Content.ReadAsStringAsync();

        using var existingResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email });

        Assert.Equal(HttpStatusCode.OK, existingResponse.StatusCode);

        var existingBody = await existingResponse.Content.ReadAsStringAsync();

        Assert.Equal(unknownBody, existingBody);
        Assert.Equal(1, _emailService.SuccessfulSendCount);
        Assert.Equal(email, _emailService.LastRecipient);
        Assert.Contains("/reset-password", _emailService.LastHtmlBody);
    }

    [Fact]
    public async Task PasswordRecovery_ResetToken_ChangesPassword_And_CannotBeReused()
    {
        var email = $"reset-{Guid.NewGuid():N}@example.invalid";
        const string originalPassword = "OriginalPass!2026";
        const string newPassword = "UpdatedPass!2026";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<
                Microsoft.AspNetCore.Identity.UserManager<User>>();

            var user = new User
            {
                UserName = email,
                Email = email,
                FullName = "Password Reset Test User",
                EmailConfirmed = true,
                IsActive = true
            };

            var created = await userManager.CreateAsync(user, originalPassword);

            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        using (var originalLogin = await Client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password = originalPassword }))
        {
            Assert.Equal(HttpStatusCode.OK, originalLogin.StatusCode);
        }

        using (var forgotResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email }))
        {
            Assert.Equal(HttpStatusCode.OK, forgotResponse.StatusCode);
        }

        Assert.Equal(email, _emailService.LastRecipient);

        var html = WebUtility.HtmlDecode(_emailService.LastHtmlBody);
        var linkMatch = Regex.Match(html, "href=\"([^\"]+/reset-password[^\"]+)\"");

        Assert.True(linkMatch.Success, "Password reset email has no reset link.");

        var resetUrl = new Uri(linkMatch.Groups[1].Value);
        var parameters = Microsoft.AspNetCore.WebUtilities.QueryHelpers
            .ParseQuery(resetUrl.Query);

        var userId = parameters["userId"].ToString();
        var token = parameters["token"].ToString();

        Assert.False(string.IsNullOrWhiteSpace(userId));
        Assert.False(string.IsNullOrWhiteSpace(token));

        using (var invalidReset = await Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new
            {
                userId,
                token = "invalid-reset-token",
                newPassword,
                confirmPassword = newPassword
            }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalidReset.StatusCode);
        }

        using (var successfulReset = await Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new
            {
                userId,
                token,
                newPassword,
                confirmPassword = newPassword
            }))
        {
            Assert.Equal(HttpStatusCode.OK, successfulReset.StatusCode);
        }

        using (var oldLogin = await Client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password = originalPassword }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        }

        using (var newLogin = await Client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password = newPassword }))
        {
            Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
        }

        using (var reusedReset = await Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new
            {
                userId,
                token,
                newPassword = "AnotherPass!2026",
                confirmPassword = "AnotherPass!2026"
            }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, reusedReset.StatusCode);
        }
    }

    [Fact]
    public async Task PasswordRecovery_ResetPassword_RejectsWeakPassword()
    {
        var email = $"weak-reset-{Guid.NewGuid():N}@example.invalid";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<
                Microsoft.AspNetCore.Identity.UserManager<User>>();

            var user = new User
            {
                UserName = email,
                Email = email,
                FullName = "Weak Password Test User",
                EmailConfirmed = true,
                IsActive = true
            };

            var created = await userManager.CreateAsync(
                user, "OriginalPass!2026");

            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        using (var forgotResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email }))
        {
            Assert.Equal(HttpStatusCode.OK, forgotResponse.StatusCode);
        }

        var html = WebUtility.HtmlDecode(_emailService.LastHtmlBody);
        var linkMatch = Regex.Match(html, "href=\"([^\"]+/reset-password[^\"]+)\"");

        Assert.True(linkMatch.Success, "Password reset link not found.");

        var url = new Uri(linkMatch.Groups[1].Value);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url.Query);

        var userId = query["userId"].ToString();
        var token = query["token"].ToString();

        using var resetResponse = await Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new
            {
                userId,
                token,
                newPassword = "weakpassword123",
                confirmPassword = "weakpassword123"
            });

        Assert.Equal(HttpStatusCode.BadRequest, resetResponse.StatusCode);

        using var originalLogin = await Client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password = "OriginalPass!2026" });

        Assert.Equal(HttpStatusCode.OK, originalLogin.StatusCode);
    }

    [Fact]
    public async Task PasswordRecovery_EmailFailure_DoesNotExposeAccount()
    {
        var email = $"smtp-failure-{Guid.NewGuid():N}@example.invalid";
        var unknownEmail = $"unknown-{Guid.NewGuid():N}@example.invalid";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<
                Microsoft.AspNetCore.Identity.UserManager<User>>();

            var user = new User
            {
                UserName = email,
                Email = email,
                FullName = "SMTP Failure Test User",
                EmailConfirmed = true,
                IsActive = true
            };

            var created = await userManager.CreateAsync(
                user, "OriginalPass!2026");

            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        using var unknownResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email = unknownEmail });

        Assert.Equal(HttpStatusCode.OK, unknownResponse.StatusCode);

        var unknownBody = await unknownResponse.Content.ReadAsStringAsync();

        _emailService.FailNextSends = 1;

        using var failedDeliveryResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email });

        Assert.Equal(HttpStatusCode.OK, failedDeliveryResponse.StatusCode);

        var failedDeliveryBody =
            await failedDeliveryResponse.Content.ReadAsStringAsync();

        Assert.Equal(unknownBody, failedDeliveryBody);
        Assert.Equal(0, _emailService.SuccessfulSendCount);
        Assert.Equal(0, _emailService.FailNextSends);
    }

    [Fact]
    public async Task Account_Context_Uses_Active_Memberships_And_Revocation_Invalidates_Issued_Tokens()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            db.OrganizationMemberships.Add(new OrganizationMembership
            {
                OrganizationId = _organizationBId, UserId = _userId, Role = "ComplaintHandler"
            });
            await db.SaveChangesAsync();
        }

        using var context = AuthorizedRequest(HttpMethod.Get, "/api/me");
        using var response = await Client.SendAsync(context);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var memberships = document.RootElement.GetProperty("memberships").EnumerateArray().ToArray();
        Assert.Equal(2, memberships.Length);
        Assert.Contains("ManageOrganization", memberships[0].GetProperty("permissions").GetRawText());
        Assert.Contains("ViewAssignedComplaints", memberships[1].GetProperty("permissions").GetRawText());
        Assert.DoesNotContain("ManageOrganization", memberships[1].GetProperty("permissions").GetRawText());

        using var revoke = AuthorizedRequest(HttpMethod.Post, "/api/me/sessions/revoke");
        using var oldSession = AuthorizedRequest(HttpMethod.Get, "/api/me");
        Assert.Equal(HttpStatusCode.NoContent, (await Client.SendAsync(revoke)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.SendAsync(oldSession)).StatusCode);
    }

    [Fact]
    public async Task Registration_Responds_The_Same_For_New_And_Existing_Emails()
    {
        const string password = "FreshAccess!2026";
        const string email = "repeat-recipient@example.invalid";
        object Body(string value) => new
        {
            fullName = "Repeat Recipient", email = value, password, confirmPassword = password
        };

        using var first = await Client.PostAsJsonAsync("/api/auth/register", Body(email));
        var firstEmail = _emailService.LastHtmlBody;
        using var second = await Client.PostAsJsonAsync("/api/auth/register", Body(email));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(first.StatusCode, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Contains("/verify-email", firstEmail);
        Assert.DoesNotContain("/verify-email", _emailService.LastHtmlBody);
        Assert.Contains("already has an account", _emailService.LastHtmlBody);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == email));
    }

    [Fact]
    public async Task Unverified_Account_Is_Not_Revealed_By_A_Wrong_Password()
    {
        const string email = "unverified-signin@example.invalid";
        const string password = "FreshAccess!2026";
        using var registered = await Client.PostAsJsonAsync("/api/auth/register",
            new { fullName = "Unverified Person", email, password, confirmPassword = password });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);

        using var wrong = await Client.PostAsJsonAsync("/api/auth/login",
            new { email, password = "WrongAccess!2026" });
        using var unknown = await Client.PostAsJsonAsync("/api/auth/login",
            new { email = "nobody@example.invalid", password = "WrongAccess!2026" });
        using var right = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(unknown.StatusCode, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, right.StatusCode);
    }
}
