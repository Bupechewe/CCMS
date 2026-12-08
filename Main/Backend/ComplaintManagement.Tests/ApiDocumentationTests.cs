using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ComplaintManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class ApiDocumentationTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    private async Task<JsonElement> ReadJson(HttpRequestMessage request)
    {
        using (request)
        {
            using var response = await Client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{request.RequestUri}: {response.StatusCode} {text}");
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            return document.RootElement.Clone();
        }
    }

    private Task<JsonElement> Document() =>
        ReadJson(new HttpRequestMessage(HttpMethod.Get, "/swagger/v1/swagger.json"));

    [Fact]
    public async Task EveryOperation_HasASummaryAnAccessNoteAndResponses()
    {
        var operations = (await Document()).GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject(), (path, operation) => (path.Name, operation))
            .ToList();

        Assert.True(operations.Count >= 88);
        Assert.All(operations, item =>
        {
            var name = $"{item.operation.Name} {item.Name}";
            var operation = item.operation.Value;
            Assert.True(operation.TryGetProperty("summary", out _), $"No summary: {name}");
            Assert.True(operation.TryGetProperty("description", out var description) &&
                description.GetString()!.StartsWith("Access:", StringComparison.Ordinal), $"No access note: {name}");
            Assert.Contains(operation.GetProperty("responses").EnumerateObject(), r => r.Name.StartsWith('2'));
        });
    }

    [Fact]
    public async Task DocumentedResponseSchemas_MatchRealResponses()
    {
        var organization = $"/api/organizations/{_organizationAId}";
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            await db.Organizations.Where(o => o.Id == _organizationAId)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.AllowGuestSubmissions, true));
        }

        // Enough data that most lists are not empty.
        HttpRequestMessage Send(HttpMethod method, string path, object body)
        {
            var request = AuthorizedRequest(method, path);
            request.Content = JsonContent.Create(body);
            return request;
        }

        await ReadJson(Send(HttpMethod.Post, organization + "/categories", new { name = "Water", code = "WATER" }));
        await ReadJson(Send(HttpMethod.Post, organization + "/departments", new { name = "Works", code = "WORKS" }));
        await ReadJson(Send(HttpMethod.Put, organization + "/sla-policy",
            new { responseTargetMinutes = 60, resolutionTargetMinutes = 600, isActive = true }));
        await ReadJson(Send(HttpMethod.Post, organization + "/invitations",
            new { email = "invitee@example.invalid", role = "ComplaintHandler" }));
        var submit = new HttpRequestMessage(HttpMethod.Post, $"/api/public/organizations/{_organizationASlug}/complaints")
        {
            Content = JsonContent.Create(new
            {
                acceptedTerms = "platform:1", subject = "Guest case", description = "Details", submissionMode = "guest",
                guestName = "Guest", guestEmail = "guest@example.invalid"
            })
        };
        var submitted = await ReadJson(submit);
        var reference = submitted.GetProperty("reference").GetString()!;
        var token = submitted.GetProperty("guestAccessToken").GetString()!;
        int complaintId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            complaintId = await db.Complaints.Where(c => c.PublicReference == reference).Select(c => c.Id).SingleAsync();
        }

        var complaint = $"{organization}/complaints/{complaintId}";
        await ReadJson(Send(HttpMethod.Patch, complaint + "/assignment", new { assignedToUserId = handler.UserId }));
        await ReadJson(Send(HttpMethod.Patch, complaint + "/priority", new { priority = "High", reason = "Test" }));
        await ReadJson(Send(HttpMethod.Post, complaint + "/messages", new { body = "Hello", messageType = "PublicReply" }));
        var upload = AuthorizedRequest(HttpMethod.Post, complaint + "/attachments");
        var file = new MultipartFormDataContent();
        file.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("notes")), "file", "notes.txt");
        upload.Content = file;
        await ReadJson(upload);

        var document = await Document();
        var checkedPaths = new List<string>();
        foreach (var path in document.GetProperty("paths").EnumerateObject())
        {
            if (!path.Value.TryGetProperty("get", out var operation)) continue;
            if (!operation.GetProperty("responses").TryGetProperty("200", out var success) ||
                !success.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("application/json", out var json)) continue;

            var url = path.Name
                .Replace("{organizationId}", _organizationAId.ToString())
                .Replace("{complaintId}", complaintId.ToString())
                .Replace("{slug}", _organizationASlug)
                .Replace("{reference}", reference)
                .Replace("/{membershipId}", string.Empty);
            if (url.Contains('{')) continue;

            var guest = path.Name.StartsWith("/api/public/complaints/", StringComparison.Ordinal);
            var request = guest ? new HttpRequestMessage(HttpMethod.Get, url) : AuthorizedRequest(HttpMethod.Get, url);
            if (guest) request.Headers.Add("X-Guest-Access-Token", token);
            using var response = await Client.SendAsync(request);
            // Records the seeded caller has no right to or does not have (for example, own submissions).
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) continue;
            Assert.True(response.IsSuccessStatusCode, $"{url}: {response.StatusCode}");
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            AssertShape(document, json.GetProperty("schema"), body.RootElement, url);
            checkedPaths.Add(path.Name);
        }

        Assert.True(checkedPaths.Count >= 35, $"Only {checkedPaths.Count} paths checked: {string.Join(", ", checkedPaths)}");
    }

    private static JsonElement Resolve(JsonElement document, JsonElement schema)
    {
        foreach (var wrapper in new[] { "allOf", "oneOf" })
            if (schema.TryGetProperty(wrapper, out var options))
                schema = options.EnumerateArray().First();
        while (schema.TryGetProperty("$ref", out var reference))
            schema = document.GetProperty("components").GetProperty("schemas")
                .GetProperty(reference.GetString()!.Split('/')[^1]);
        return schema;
    }

    private static void AssertShape(JsonElement document, JsonElement schema, JsonElement value, string at)
    {
        if (value.ValueKind == JsonValueKind.Null) return;
        schema = Resolve(document, schema);
        if (value.ValueKind == JsonValueKind.Array)
        {
            Assert.True(schema.TryGetProperty("items", out var items), $"{at}: documented as something else than a list");
            foreach (var item in value.EnumerateArray()) AssertShape(document, items, item, at + "[]");
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            Assert.True(schema.TryGetProperty("properties", out var properties), $"{at}: no documented properties");
            Assert.Equal(
                $"{at}: {string.Join(',', properties.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal))}",
                $"{at}: {string.Join(',', value.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal))}");
            foreach (var property in value.EnumerateObject())
                AssertShape(document, properties.GetProperty(property.Name), property.Value, $"{at}.{property.Name}");
        }
    }
}
