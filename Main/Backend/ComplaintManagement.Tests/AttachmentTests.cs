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
public sealed class AttachmentTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    [Fact]
    public async Task Anonymous_Complainant_File_Names_Are_Replaced_And_Staff_File_Names_Are_Kept()
    {
        var portal = $"/api/public/organizations/{_organizationASlug}";
        using (var settings = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            settings.Content = JsonContent.Create(new
            {
                allowRegisteredSubmissions = false, allowGuestSubmissions = false,
                allowAnonymousSubmissions = true, anonymousRetentionDays = 90
            });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(settings)).StatusCode);
        }
        using var submitted = await Client.PostAsJsonAsync(portal + "/complaints",
            new { acceptedTerms = "platform:1", submissionMode = "anonymous", subject = "Anonymous files", description = "With evidence." });
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        using var receipt = JsonDocument.Parse(await submitted.Content.ReadAsStringAsync());
        var reference = receipt.RootElement.GetProperty("reference").GetString();
        var token = receipt.RootElement.GetProperty("guestAccessToken").GetString();
        int complaintId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            complaintId = (await db.Complaints.SingleAsync(c => c.PublicReference == reference)).Id;
        }

        async Task<JsonDocument> Upload(HttpRequestMessage request, byte[] content, string name)
        {
            using var multipart = new MultipartFormDataContent();
            multipart.Add(new ByteArrayContent(content), "file", name);
            request.Content = multipart;
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }

        HttpRequestMessage GuestUpload()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/public/complaints/{reference}/attachments");
            request.Headers.Add("X-Guest-Access-Token", token);
            return request;
        }

        using var first = await Upload(GuestUpload(),
            TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png), "John Banda passport.PNG");
        using var second = await Upload(GuestUpload(),
            TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Jpeg), "Holiday in Ndola.jpeg");
        Assert.Equal("attachment-1.png", first.RootElement.GetProperty("originalFileName").GetString());
        Assert.Equal("attachment-2.jpeg", second.RootElement.GetProperty("originalFileName").GetString());

        using var staff = await Upload(
            AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/complaints/{complaintId}/attachments"),
            Encoding.UTF8.GetBytes("Interview notes"), "staff-notes.txt");
        Assert.Equal("staff-notes.txt", staff.RootElement.GetProperty("originalFileName").GetString());

        using var storedScope = Factory.Services.CreateScope();
        var storedDb = storedScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var names = await storedDb.ComplaintAttachments.Where(a => a.ComplaintId == complaintId)
            .OrderBy(a => a.Id).Select(a => a.OriginalFileName).ToListAsync();
        Assert.Equal(["attachment-1.png", "attachment-2.jpeg", "staff-notes.txt"], names);

        var id = first.RootElement.GetProperty("id").GetInt64();
        using var download = GuestUpload();
        download.Method = HttpMethod.Get;
        download.RequestUri = new Uri($"/api/public/complaints/{reference}/attachments/{id}", UriKind.Relative);
        using var downloaded = await Client.SendAsync(download);
        Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
        var disposition = downloaded.Content.Headers.ContentDisposition!.ToString();
        Assert.Contains("attachment-1.png", disposition);
        Assert.DoesNotContain("Banda", disposition);
        Assert.DoesNotContain("passport", disposition);
    }

    [Fact]
    public async Task Attachment_File_Survives_Exception_After_Database_Commit()
    {
        using var upload = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments");

        using var multipart = new MultipartFormDataContent();
        multipart.Add(
            new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.7\nCommit fault test\n")),
            "file",
            "commit-fault.pdf");
        upload.Content = multipart;

        _commitFault.Arm();
        try
        {
            using var response = await Client.SendAsync(upload);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.True(_commitFault.WasTriggered, "The commit fault was not triggered.");
        }
        finally
        {
            _commitFault.Disarm();
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        var row = await db.ComplaintAttachments.AsNoTracking()
            .SingleAsync(a => a.ComplaintId == _complaintAId);

        Assert.NotNull(row.StorageKey);

        var storage = scope.ServiceProvider.GetRequiredService<IAttachmentStorage>();
        await using var storedFile = await storage.OpenReadAsync(
            row.StorageKey!, CancellationToken.None);

        Assert.NotNull(storedFile);
        Assert.Equal((int)'%', storedFile.ReadByte());
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(
            a => a.OrganizationId == _organizationAId &&
                 a.EventType == "ComplaintAttachmentUploaded"));
    }

    [Fact]
    public async Task Attachment_Upload_Download_Visibility_And_Soft_Delete_Are_Enforced()
    {
        var complainant = await CreateConfirmedUserAsync("attachment-complainant@example.invalid");
        var reference = await GetComplaintReferenceAsync(complainant);
        var upload = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments?visibility=Internal");
        using (var multipart = new MultipartFormDataContent())
        {
            multipart.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.7\nCCMS attachment test\n")), "file", "evidence.pdf");
            upload.Content = multipart;
            var response = await Client.SendAsync(upload);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var attachmentId = document.RootElement.GetProperty("id").GetInt64();

            using var staffList = AuthorizedRequest(HttpMethod.Get,
                $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments");
            var listed = await Client.SendAsync(staffList);
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
            Assert.Contains("Internal", await listed.Content.ReadAsStringAsync());

            using var publicList = AuthorizedRequestAs(complainant, HttpMethod.Get, $"/api/public/complaints/{reference}/attachments");
            var publicRows = await Client.SendAsync(publicList);
            Assert.Equal(HttpStatusCode.OK, publicRows.StatusCode);
            Assert.DoesNotContain("evidence.pdf", await publicRows.Content.ReadAsStringAsync());

            using var staffDownload = AuthorizedRequest(HttpMethod.Get,
                $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments/{attachmentId}/download");
            var download = await Client.SendAsync(staffDownload);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal("application/pdf", download.Content.Headers.ContentType!.MediaType);
            Assert.Equal("%PDF-1.7\nCCMS attachment test\n", await download.Content.ReadAsStringAsync());

            using var publicDownload = AuthorizedRequest(HttpMethod.Get,
                $"/api/public/complaints/{reference}/attachments/{attachmentId}");
            Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(publicDownload)).StatusCode);

            using var delete = AuthorizedRequest(HttpMethod.Delete,
                $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments/{attachmentId}?reason=Test+cleanup");
            Assert.Equal(HttpStatusCode.NoContent, (await Client.SendAsync(delete)).StatusCode);
        }

        using var verifyScope = Factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var row = await db.ComplaintAttachments.SingleAsync();
        Assert.NotNull(row.DeletedAt);
        Assert.Equal(_userId, row.DeletedByUserId);
        Assert.NotNull(row.StorageKey); // Bytes remain private during the retention period.
        Assert.Null(row.PurgedAt);
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.EventType == "ComplaintAttachmentUploaded"));
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.EventType == "ComplaintAttachmentDeleted"));
    }

    [Fact]
    public async Task Attachment_Cannot_Be_Accessed_Through_Another_Tenant_Route()
    {
        using var request = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/complaints/{_complaintAId}/attachments");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Stored_Photo_Cleanup_Dry_Run_Changes_Nothing_And_Apply_Cleans_Once_And_Updates_Size_And_Hash()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<ComplaintManagement.Application.Interfaces.IAttachmentStorage>();

        // Files are stored exactly as an older version of the app would have kept them: not cleaned.
        async Task<ComplaintAttachment> Seed(byte[] content, string contentType, string name)
        {
            var clean = TestImages.Picture(contentType == "image/png" ? SkiaSharp.SKEncodedImageFormat.Png : SkiaSharp.SKEncodedImageFormat.Jpeg);
            await using var source = new MemoryStream(clean);
            var saved = await storage.SaveAsync(source, name, CancellationToken.None);
            await storage.ReplaceAsync(saved.StorageKey, content, CancellationToken.None);
            var row = new ComplaintAttachment
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, StorageKey = saved.StorageKey,
                OriginalFileName = name, ContentType = contentType, SizeBytes = content.LongLength,
                Sha256Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)), Visibility = "Public", CreatedAt = DateTime.UtcNow
            };
            db.ComplaintAttachments.Add(row);
            await db.SaveChangesAsync();
            return row;
        }

        var dirtyPng = TestImages.PngWithTextChunk(TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png));
        var dirtyJpeg = TestImages.JpegWithMetadata(TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Jpeg), 6);
        var cleanPng = TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png);
        var png = await Seed(dirtyPng, "image/png", "a.png");
        var jpeg = await Seed(dirtyJpeg, "image/jpeg", "b.jpg");
        var clean = await Seed(cleanPng, "image/png", "c.png");
        var tamperedOriginal = await Seed(dirtyPng, "image/png", "d.png");
        await storage.ReplaceAsync(tamperedOriginal.StorageKey!, TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png, 8, 8), CancellationToken.None);

        async Task<byte[]> Read(string key)
        {
            await using var stream = (await storage.OpenReadAsync(key, CancellationToken.None))!;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            return buffer.ToArray();
        }

        var dry = await new ComplaintManagement.Infrastructure.Jobs.StoredPhotoCleaner(db, storage)
            .RunAsync(apply: false, log: null, CancellationToken.None);
        Assert.False(dry.Applied);
        Assert.Equal((4, 2, 1, 1), (dry.Scanned, dry.Cleaned, dry.AlreadyClean, dry.ChangedOnDisk));
        Assert.Equal(dirtyPng, await Read(png.StorageKey!));
        Assert.Equal(dirtyPng.LongLength, (await db.ComplaintAttachments.AsNoTracking().SingleAsync(a => a.Id == png.Id)).SizeBytes);

        var applied = await new ComplaintManagement.Infrastructure.Jobs.StoredPhotoCleaner(db, storage)
            .RunAsync(apply: true, log: null, CancellationToken.None);
        Assert.Equal((4, 2, 0), (applied.Scanned, applied.Cleaned, applied.Failed));

        foreach (var (row, original) in new[] { (png, dirtyPng), (jpeg, dirtyJpeg) })
        {
            var stored = await db.ComplaintAttachments.AsNoTracking().SingleAsync(a => a.Id == row.Id);
            var onDisk = await Read(stored.StorageKey!);
            Assert.False(TestImages.Contains(onDisk, TestImages.Secret));
            Assert.NotEqual(original, onDisk);
            Assert.Equal(onDisk.LongLength, stored.SizeBytes);
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(onDisk)), stored.Sha256Hash);
            Assert.Equal(row.OriginalFileName, stored.OriginalFileName);
        }
        Assert.Equal(cleanPng, await Read(clean.StorageKey!));

        // A second run finds nothing to do and leaves every file byte-for-byte as it is.
        var before = await Read(jpeg.StorageKey!);
        var again = await new ComplaintManagement.Infrastructure.Jobs.StoredPhotoCleaner(db, storage)
            .RunAsync(apply: true, log: null, CancellationToken.None);
        Assert.Equal((0, 3, 1), (again.Cleaned, again.AlreadyClean, again.ChangedOnDisk));
        Assert.Equal(before, await Read(jpeg.StorageKey!));

        // The attachment still downloads through the normal route with the stored hash.
        using var download = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments/{png.Id}/download");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(download)).StatusCode);
    }

    [Fact]
    public async Task Attachment_Database_Rejects_Organization_And_Complaint_Tenant_Mismatch()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        db.ComplaintAttachments.Add(new ComplaintAttachment
        {
            OrganizationId = _organizationBId,
            ComplaintId = _complaintAId,
            StorageKey = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            OriginalFileName = "evidence.pdf",
            ContentType = "application/pdf",
            SizeBytes = 16,
            Sha256Hash = new string('A', 64),
            Visibility = "Public",
            CreatedAt = DateTime.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Guest_Can_Upload_And_Download_Public_Attachment_With_Guest_Token()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var created = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { acceptedTerms = "platform:1", subject = "Guest attachment", description = "Supporting evidence.", guestName = "Guest Person", guestEmail = "guest-file@example.com" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reference = doc.RootElement.GetProperty("reference").GetString()!;
        var token = doc.RootElement.GetProperty("guestAccessToken").GetString()!;

        var uploadedPng = TestImages.PngWithTextChunk(TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png));
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/public/complaints/{reference}/attachments");
        upload.Headers.Add("X-Guest-Access-Token", token);
        using (var multipart = new MultipartFormDataContent())
        {
            multipart.Add(new ByteArrayContent(uploadedPng), "file", "photo.png");
            upload.Content = multipart;
            var response = await Client.SendAsync(upload);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var attachmentDoc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var id = attachmentDoc.RootElement.GetProperty("id").GetInt64();

            using var downloadRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/public/complaints/{reference}/attachments/{id}");
            downloadRequest.Headers.Add("X-Guest-Access-Token", token);
            var download = await Client.SendAsync(downloadRequest);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal("image/png", download.Content.Headers.ContentType!.MediaType);
            var downloaded = await download.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, downloaded[..8]);
            Assert.False(TestImages.Contains(downloaded, TestImages.Secret));
            Assert.Equal(downloaded.LongLength, attachmentDoc.RootElement.GetProperty("sizeBytes").GetInt64());
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(downloaded)),
                attachmentDoc.RootElement.GetProperty("sha256Hash").GetString());
        }
    }

    [Fact]
    public async Task Attachment_Rejects_Mismatched_File_Extension_And_Content()
    {
        using var upload = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments");
        using (var multipart = new MultipartFormDataContent())
        {
            multipart.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("this is not a PDF")), "file", "spoofed.pdf");
            upload.Content = multipart;
            var response = await Client.SendAsync(upload);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Empty(await db.ComplaintAttachments.ToListAsync());
    }

    [Fact]
    public async Task Attachment_Cleanup_Purges_Expired_Files_And_Audits_Purges_And_Skips()
    {
        var goodKey = new string('A', 64);
        var badKey = "invalid-storage-key";
        long goodId, badId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            ComplaintAttachment Expired(string key, int daysAgo) => new()
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, StorageKey = key,
                OriginalFileName = "old.txt", ContentType = "text/plain; charset=utf-8", SizeBytes = 1,
                Sha256Hash = new string('0', 64), CreatedAt = DateTime.UtcNow.AddDays(-60),
                DeletedAt = DateTime.UtcNow.AddDays(-daysAgo)
            };
            var good = Expired(goodKey, 45);
            var bad = Expired(badKey, 40);
            db.ComplaintAttachments.AddRange(good, bad);
            await db.SaveChangesAsync();
            (goodId, badId) = (good.Id, bad.Id);
        }

        var worker = new ComplaintManagement.Api.HostedServices.AttachmentRetentionWorker(
            Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ComplaintManagement.Api.HostedServices.AttachmentRetentionWorker>.Instance,
            Microsoft.Extensions.Options.Options.Create(
                new ComplaintManagement.Infrastructure.Attachments.AttachmentStorageOptions { RetentionDays = 30, PurgeIntervalHours = 1 }));

        Assert.Equal((1, 1), await worker.PurgeExpiredAsync(CancellationToken.None));

        using var verify = Factory.Services.CreateScope();
        var verifyDb = verify.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.NotNull((await verifyDb.ComplaintAttachments.AsNoTracking().SingleAsync(a => a.Id == goodId)).PurgedAt);
        Assert.Null((await verifyDb.ComplaintAttachments.AsNoTracking().SingleAsync(a => a.Id == badId)).PurgedAt);
        Assert.Single(await verifyDb.OrganizationAuditEvents.Where(e => e.EventType == "ComplaintAttachmentPurged").ToListAsync());
        Assert.Single(await verifyDb.OrganizationAuditEvents.Where(e => e.EventType == "ComplaintAttachmentPurgeSkipped").ToListAsync());
    }
}
