using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Infrastructure.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class NotificationEmailTests(SqlServerFixture sqlServer) : NotificationTestBase(sqlServer)
{
    [Fact]
    public async Task Email_CarriesEventTitleShortReferenceAndLink_AndNothingElse()
    {
        var complainant = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var reference = await ArrangeComplaintAsync(complainant, handler.UserId);
        await Db(db => db.Complaints.Where(c => c.Id == _complaintAId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.Subject, "Leak <b>here</b>"), Ct));

        await StaffMessageAsync(handler.UserId, "PublicReply", "SECRET-REPLY-TEXT");
        await ComplainantReplyAsync(complainant, reference, "SECRET-ANSWER-TEXT");
        await DeliverAsync();

        Assert.Equal(2, _emailService.Sent.Count);
        var shortReference = NotificationEvents.ShortReference(reference);
        Assert.All(_emailService.Sent, sent =>
        {
            Assert.DoesNotContain(Description, sent.HtmlBody);
            Assert.DoesNotContain("SECRET-", sent.HtmlBody + sent.Subject);
            Assert.DoesNotContain("<b>", sent.HtmlBody);
            Assert.Contains("Leak &lt;b&gt;here&lt;/b&gt;", sent.HtmlBody);
            Assert.Contains(HtmlEncoder.Default.Encode(shortReference), sent.HtmlBody);
            Assert.Contains(shortReference, sent.Subject);
        });

        var toComplainant = _emailService.Sent.Single(s => s.HtmlBody.Contains("New reply from the organization"));
        Assert.Contains($"https://example.invalid/public/complaints/{reference}/track?mode=registered", toComplainant.HtmlBody);
        var toHandler = _emailService.Sent.Single(s => s.HtmlBody.Contains("New reply from the complainant"));
        Assert.Contains($"https://example.invalid/complaints/{_complaintAId}?organization={_organizationAId}",
            toHandler.HtmlBody);
    }

    [Fact]
    public async Task ARequestNeverWaitsForEmail_AndAFailureIsLoggedWithoutContent()
    {
        var complainant = await CreateOutsiderAsync();
        await ArrangeComplaintAsync(complainant);
        _emailService.FailNextSends = 1;

        await StaffMessageAsync(_userId, "PublicReply", "Reply");
        Assert.Equal(0, _emailService.SuccessfulSendCount);
        Assert.Equal(1, _emailService.FailNextSends); // Nothing was attempted during the request.

        await DeliverAsync();

        var queued = await Db(db => db.NotificationOutboxMessages.SingleAsync(Ct));
        Assert.Equal("DeliveryFailed", queued.LastErrorCode);
        Assert.Equal(1, queued.AttemptCount);
        var log = ReadLog();
        Assert.Contains($"Notification e-mail {queued.Id} failed on attempt 1 of 5.", log);
        Assert.DoesNotContain("Tenant A complaint", log);
        Assert.DoesNotContain(await EmailOf(complainant), log);
        Assert.DoesNotContain("Simulated SMTP failure", log);
    }

    [Fact]
    public async Task SmtpSender_DeliversWithoutSignInToALocalTestServer()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = ReceiveOneMessageAsync(listener, Ct);

        await Sender(((IPEndPoint)listener.LocalEndpoint).Port)
            .SendEmailAsync("someone@example.invalid", "Subject line", "<p>Hello</p>", Ct);

        var (commands, message) = await server;
        Assert.DoesNotContain(commands, c => c.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Subject: Subject line", message);
        Assert.Contains("To: someone@example.invalid", message);
        Assert.Contains("From: CCMS <no-reply@example.invalid>", message);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("None", false)]
    [InlineData("starttls", true)]
    public void SecurityMode_DecidesWhetherToSignIn(string mode, bool signsIn)
    {
        var options = new EmailOptions { SecurityMode = mode };
        Assert.True(options.HasValidSecurityMode);
        Assert.Equal(signsIn, options.Authenticates);
        Assert.False(new EmailOptions { SecurityMode = "plain" }.HasValidSecurityMode);
    }

    /// <summary>Runs only when Mailpit is listening (see docs/EMAIL-TESTING.md); otherwise it is skipped.</summary>
    [Fact]
    public async Task Mailpit_ReceivesAMessage()
    {
        using var http = new HttpClient { BaseAddress = new Uri("http://localhost:8025"), Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            (await http.GetAsync("/api/v1/info", Ct)).EnsureSuccessStatusCode();
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            Assert.Skip("Mailpit is not running on localhost (SMTP 1025, web 8025).");
        }

        var subject = $"CCMS test {Guid.NewGuid():N}";
        await Sender(1025).SendEmailAsync("someone@example.invalid", subject, "<p>Hello</p>", Ct);

        var found = await http.GetStringAsync($"/api/v1/search?query={Uri.EscapeDataString(subject)}", Ct);
        using var json = JsonDocument.Parse(found);
        Assert.Equal(1, json.RootElement.GetProperty("messages_count").GetInt32());
    }

    private static MailKitEmailService Sender(int port) => new(Options.Create(new EmailOptions
    {
        SmtpHost = "127.0.0.1", SmtpPort = port, SecurityMode = "None",
        SenderEmail = "no-reply@example.invalid", SenderName = "CCMS"
    }), NullLogger<MailKitEmailService>.Instance);

    // Just enough of the protocol to accept one message.
    private static async Task<(List<string> Commands, string Message)> ReceiveOneMessageAsync(
        TcpListener listener, CancellationToken ct)
    {
        using var client = await listener.AcceptTcpClientAsync(ct);
        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
        await using var writer = new StreamWriter(client.GetStream(), new ASCIIEncoding()) { NewLine = "\r\n", AutoFlush = true };
        var commands = new List<string>();
        var message = new StringBuilder();
        await writer.WriteLineAsync("220 test ready");
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            commands.Add(line);
            var verb = line.Split(' ')[0].ToUpperInvariant();
            if (verb == "DATA")
            {
                await writer.WriteLineAsync("354 go on");
                while (await reader.ReadLineAsync(ct) is { } data && data != ".") message.AppendLine(data);
                await writer.WriteLineAsync("250 accepted");
            }
            else if (verb == "QUIT")
            {
                await writer.WriteLineAsync("221 bye");
                break;
            }
            else
            {
                await writer.WriteLineAsync("250 ok");
            }
        }

        return (commands, message.ToString());
    }
}
