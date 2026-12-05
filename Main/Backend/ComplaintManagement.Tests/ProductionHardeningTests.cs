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
public sealed class ProductionHardeningTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    [Fact]
    public async Task Production_Cors_Allows_Configured_Origin_And_Preflight()
    {
        const string origin = "https://frontend.example.invalid";

        // Diagnose whether the test-host configuration reached
        // the CORS policy created during application startup.
        var corsOptions = Factory.Services
            .GetRequiredService<
                Microsoft.Extensions.Options.IOptions<
                    Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>>()
            .Value;

        var corsPolicy = corsOptions.GetPolicy("ConfiguredFrontend");

        Assert.NotNull(corsPolicy);

        Assert.True(
            corsPolicy.Origins.Contains(origin),
            "ConfiguredFrontend does not contain the expected origin. " +
            "Loaded origins: " +
            string.Join(", ", corsPolicy.Origins));

        using (var request = new HttpRequestMessage(
            HttpMethod.Get, "/api/health"))
        {
            request.Headers.Add("Origin", origin);

            using var response = await Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            Assert.True(response.Headers.TryGetValues(
                "Access-Control-Allow-Origin", out var origins));

            Assert.Equal(origin, Assert.Single(origins!));

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Credentials"));
        }

        // Preflight must succeed without a JWT token.
        using (var request = new HttpRequestMessage(
            HttpMethod.Options,
            $"/api/organizations/{_organizationAId}/reports/summary"))
        {
            request.Headers.Add("Origin", origin);
            request.Headers.Add(
                "Access-Control-Request-Method", "GET");
            request.Headers.Add(
                "Access-Control-Request-Headers", "authorization");

            using var response = await Client.SendAsync(request);

            Assert.Equal(
                HttpStatusCode.NoContent, response.StatusCode);

            Assert.True(response.Headers.TryGetValues(
                "Access-Control-Allow-Origin", out var origins));

            Assert.Equal(origin, Assert.Single(origins!));

            Assert.True(response.Headers.TryGetValues(
                "Access-Control-Allow-Methods", out var methods));

            Assert.Contains("GET", string.Join(",", methods!));

            Assert.True(response.Headers.TryGetValues(
                "Access-Control-Allow-Headers", out var headers));

            Assert.Contains(
                "authorization",
                string.Join(",", headers!),
                StringComparison.OrdinalIgnoreCase);

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Credentials"));
        }
    }

    [Fact]
    public async Task Production_Cors_Rejects_Unconfigured_Origins()
    {
        const string unapprovedOrigin =
            "https://unapproved.example.invalid";

        using (var request = new HttpRequestMessage(
            HttpMethod.Get, "/api/health"))
        {
            request.Headers.Add("Origin", unapprovedOrigin);

            using var response = await Client.SendAsync(request);

            // CORS does not prevent non-browser HTTP requests.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            // Without this header, browsers cannot read the response.
            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Origin"));

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Credentials"));
        }

        using (var request = new HttpRequestMessage(
            HttpMethod.Options,
            $"/api/organizations/{_organizationAId}/reports/summary"))
        {
            request.Headers.Add("Origin", unapprovedOrigin);
            request.Headers.Add(
                "Access-Control-Request-Method", "GET");
            request.Headers.Add(
                "Access-Control-Request-Headers", "authorization");

            using var response = await Client.SendAsync(request);

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Origin"));

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Credentials"));
        }
    }

    [Fact]
    public async Task Production_UnhandledException_Returns_Safe_ProblemDetails()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/reports/summary";

        // The fault is injected into authentication in this test host.
        // No production endpoint or production service is modified.
        _claimsTransformation.ThrowOnTransform = true;

        try
        {
            using var request = AuthorizedRequest(
                HttpMethod.Get, endpoint);

            using var response = await Client.SendAsync(request);

            Assert.Equal(
                HttpStatusCode.InternalServerError,
                response.StatusCode);

            Assert.Equal(
                "application/problem+json",
                response.Content.Headers.ContentType?.MediaType);

            var body = await response.Content.ReadAsStringAsync();

            Assert.DoesNotContain(
                FaultInjectingClaimsTransformation.SecretMarker,
                body,
                StringComparison.Ordinal);

            Assert.DoesNotContain(
                "System.InvalidOperationException",
                body,
                StringComparison.Ordinal);

            using var json = JsonDocument.Parse(body);

            Assert.Equal(
                500,
                json.RootElement.GetProperty("status").GetInt32());
        }
        finally
        {
            _claimsTransformation.ThrowOnTransform = false;
        }

        // Expected authorization failures must remain 401.
        using (var anonymous = await Client.GetAsync(endpoint))
        {
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                anonymous.StatusCode);
        }

        // Expected validation failures must remain 400.
        using (var invalid = AuthorizedRequest(
            HttpMethod.Get,
            $"{endpoint}?from=2026-01-02&to=2026-01-01"))
        {
            using var response = await Client.SendAsync(invalid);

            Assert.Equal(
                HttpStatusCode.BadRequest,
                response.StatusCode);
        }
    }
}
