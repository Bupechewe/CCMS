using System.Net;
using System.Text;
using ClosedXML.Excel;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class ReportExportTests(SqlServerFixture sqlServer) : PlatformTestBase(sqlServer)
{
    private static readonly string[] Formats = ["csv", "xlsx", "pdf"];

    [Theory]
    [InlineData("Owner")]
    [InlineData("OrganizationAdministrator")]
    public async Task RolesThatViewReports_ExportEveryFormat_AndEachExportIsRecorded(string role)
    {
        var (userId, _) = await CreateMemberAsync(role, _organizationAId);

        foreach (var format in Formats)
        {
            using var response = await ExportAsync(userId, _organizationAId, format);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.EndsWith("." + format, response.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
            Assert.StartsWith("complaint-report-", response.Content.Headers.ContentDisposition.FileName!.Trim('"'));
            Assert.True(response.Headers.CacheControl!.NoStore);
            var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
            Assert.Equal(format switch { "pdf" => "%PDF", "xlsx" => "PK\u0003\u0004", _ => "﻿\"" },
                format == "csv" ? Encoding.UTF8.GetString(bytes)[..2] : Encoding.ASCII.GetString(bytes, 0, 4));
        }

        var records = await ExportRecordsAsync();
        Assert.Equal(3, records.Count);
        Assert.All(records, record =>
        {
            Assert.Equal(userId, record.ActorUserId);
            Assert.Equal(_organizationAId, record.OrganizationId);
            Assert.InRange(record.OccurredAt, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(1));
            Assert.Contains("view=report", record.Details);
            Assert.Matches("rows=[1-9][0-9]*$", record.Details);
            Assert.DoesNotContain("Tenant", record.Details);
        });
        Assert.Equal(Formats, records.Select(r => r.Details!.Split("; ")[1]["format=".Length..]));
    }

    [Theory]
    [InlineData("ComplaintHandler")]
    [InlineData("Member")]
    [InlineData("Complainant")]
    [InlineData(null)]
    public async Task OtherRolesAndStrangers_AreRefused_AndNothingIsRecorded(string? role)
    {
        var userId = role is null ? await CreateOutsiderAsync() : (await CreateMemberAsync(role, _organizationAId)).UserId;

        foreach (var format in Formats)
        {
            using var response = await ExportAsync(userId, _organizationAId, format);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        Assert.Empty(await ExportRecordsAsync());
    }

    [Fact]
    public async Task AnotherTenantsOwner_APlatformAdministrator_AndAnonymousCallers_AreRefused()
    {
        var otherOwner = (await CreateMemberAsync("Owner", _organizationBId)).UserId;
        var (adminId, _) = await CreateAdminAsync();

        foreach (var format in Formats)
        {
            using var other = await ExportAsync(otherOwner, _organizationAId, format);
            Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
            using var admin = await ExportAsync(adminId, _organizationAId, format);
            Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
            using var anonymous = await Client.GetAsync(Path(_organizationAId, format), Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        Assert.Empty(await ExportRecordsAsync());
    }

    [Fact]
    public async Task TextThatLooksLikeAFormula_IsNeutralizedInCsvAndExcel()
    {
        var (handlerId, _) = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await Db(async db =>
        {
            (await db.Organizations.SingleAsync(o => o.Id == _organizationAId, Ct)).Name = "=HYPERLINK(1)";
            (await db.Users.SingleAsync(u => u.Id == handlerId, Ct)).FullName = "-2+3";
            var department = new OrganizationDepartment { OrganizationId = _organizationAId, Name = "@SUM(A1)" };
            var category = new ComplaintCategory { OrganizationId = _organizationAId, Name = "+cmd" };
            db.AddRange(department, category);
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId, Ct);
            complaint.Department = department;
            complaint.Category = category;
            complaint.Status = "  =1+1";
            complaint.AssignedToUserId = handlerId;
            return await db.SaveChangesAsync(Ct);
        });
        string[] hostile = ["=HYPERLINK(1)", "-2+3", "@SUM(A1)", "+cmd", "  =1+1"];

        using var csvResponse = await ExportAsync(_userId, _organizationAId, "csv");
        var csv = await csvResponse.Content.ReadAsStringAsync(Ct);
        foreach (var value in hostile)
        {
            Assert.Contains($"\"'{value}\"", csv);
            Assert.DoesNotContain($"\"{value}\"", csv);
        }

        using var xlsxResponse = await ExportAsync(_userId, _organizationAId, "xlsx");
        using var workbook = new XLWorkbook(new MemoryStream(await xlsxResponse.Content.ReadAsByteArrayAsync(Ct)));
        var cells = workbook.Worksheet(1).CellsUsed().ToList();
        Assert.All(cells, cell => Assert.False(cell.HasFormula));
        var texts = cells.Where(c => c.DataType == XLDataType.Text).Select(c => c.GetString()).ToList();
        foreach (var value in hostile) Assert.Contains("'" + value, texts);
        Assert.All(texts, text => Assert.DoesNotMatch(@"^\s*[=+\-@]", text));
    }

    [Fact]
    public async Task NoExport_CarriesComplaintContent_InternalNotes_OrPeopleWhoComplained()
    {
        var complainant = await CreateOutsiderAsync();
        await ArrangeComplaintAsync(complainant);
        await Db(async db =>
        {
            (await db.Users.SingleAsync(u => u.Id == complainant, Ct)).FullName = "SENTINELPERSON";
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId, Ct);
            complaint.Subject = "SENTINELSUBJECT";
            complaint.Description = "SENTINELDESCRIPTION";
            complaint.GuestName = "SENTINELGUEST";
            complaint.ResolutionSummary = "SENTINELRESOLUTION";
            return await db.SaveChangesAsync(Ct);
        });
        await StaffMessageAsync(_userId, "InternalNote", "SENTINELNOTE");
        await StaffMessageAsync(_userId, "PublicReply", "SENTINELREPLY");

        foreach (var format in Formats)
        {
            using var response = await ExportAsync(_userId, _organizationAId, format);
            var text = Text(format, await response.Content.ReadAsByteArrayAsync(Ct));
            Assert.Contains("Tenant", text);
            Assert.DoesNotContain("SENTINEL", text);
        }
    }

    [Fact]
    public async Task FiltersNarrowTheFile_AreRecorded_AndAnIdFromElsewhereIsNeverNamed()
    {
        var (foreign, _) = await CreateMemberAsync("ComplaintHandler", _organizationBId);
        await Db(async db =>
        {
            (await db.Users.SingleAsync(u => u.Id == foreign, Ct)).FullName = "SENTINELFOREIGN";
            return await db.SaveChangesAsync(Ct);
        });

        using var response = await ExportAsync(_userId, _organizationAId, "csv", $"&handlerId={foreign}&priority=High");
        var csv = await response.Content.ReadAsStringAsync(Ct);

        Assert.DoesNotContain("SENTINELFOREIGN", csv);
        Assert.Contains($"\"Handler\",\"{foreign}\"", csv);
        Assert.Contains("\"Total complaints\",\"0\"", csv);
        var details = Assert.Single(await ExportRecordsAsync()).Details;
        Assert.Contains($"handlerId={foreign}", details);
        Assert.Contains("priority=High", details);
    }

    [Fact]
    public async Task AnUnknownFormat_AndAnInvalidRange_AreRejectedWithoutARecord()
    {
        using var format = await ExportAsync(_userId, _organizationAId, "docx");
        Assert.Equal(HttpStatusCode.BadRequest, format.StatusCode);
        using var range = await ExportAsync(_userId, _organizationAId, "csv", "&from=2026-02-01&to=2026-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, range.StatusCode);
        Assert.Empty(await ExportRecordsAsync());
    }

    [Fact]
    public async Task TheOrganizationsAuditLog_ShowsTheExport()
    {
        using var response = await ExportAsync(_userId, _organizationAId, "pdf");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var log = (await ReadAsync(_userId, HttpMethod.Get, $"/api/organizations/{_organizationAId}/audit-events")).GetRawText();

        Assert.Contains("ReportExported", log);
        Assert.Contains("format=pdf", log);
    }

    private static string Path(int organizationId, string format) =>
        $"/api/organizations/{organizationId}/reports/export?format={format}";

    private Task<HttpResponseMessage> ExportAsync(int userId, int organizationId, string format, string query = "") =>
        Client.SendAsync(AuthorizedRequestAs(userId, HttpMethod.Get, Path(organizationId, format) + query), Ct);

    private Task<List<OrganizationAuditEvent>> ExportRecordsAsync() => Db(db => db.OrganizationAuditEvents.AsNoTracking()
        .Where(e => e.EventType == "ReportExported").OrderBy(e => e.Id).ToListAsync(Ct));

    private static string Text(string format, byte[] content)
    {
        if (format == "csv") return Encoding.UTF8.GetString(content);
        if (format == "xlsx")
        {
            using var workbook = new XLWorkbook(new MemoryStream(content));
            return string.Join('\n', workbook.Worksheet(1).CellsUsed().Select(c => c.GetFormattedString()));
        }
        using var pdf = PdfDocument.Open(content);
        return string.Concat(pdf.GetPages().Select(page => page.Text));
    }
}
