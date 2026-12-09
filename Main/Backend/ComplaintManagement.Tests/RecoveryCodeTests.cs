using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ComplaintManagement.Application.Services.Accounts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class RecoveryCodeTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    private const string NewPassword = "Recovered1!";

    [Fact]
    public async Task TenCodes_AreShownOnce_AndStoredOnlyAsKeyedHashes()
    {
        var (userId, _) = await CreateAccountAsync();
        var codes = await CreateCodesAsync(userId);

        Assert.Equal(10, codes.Length);
        Assert.Equal(10, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches("^[A-HJ-NP-Z2-9]{5}-[A-HJ-NP-Z2-9]{5}$", code));

        var stored = await WithDbAsync(db => db.BackupCodes.Where(c => c.UserId == userId).ToListAsync());
        Assert.Equal(10, stored.Count);
        Assert.All(stored, row => Assert.Equal(64, row.CodeHash.Length));

        using var request = AuthorizedRequestAs(userId, HttpMethod.Get, "/api/me/backup-codes");
        using var status = await Client.SendAsync(request);
        var text = await status.Content.ReadAsStringAsync();
        Assert.Equal(10, JsonDocument.Parse(text).RootElement.GetProperty("remaining").GetInt32());
        Assert.All(codes, code => Assert.DoesNotContain(code, text));
        Assert.All(codes, code => Assert.DoesNotContain(code, ReadLog()));
    }

    [Fact]
    public async Task CreatingCodes_NeedsThePassword()
    {
        var (userId, _) = await CreateAccountAsync();
        using var request = AuthorizedRequestAs(userId, HttpMethod.Post, "/api/me/backup-codes");
        request.Content = JsonContent.Create(new { currentPassword = "Mistaken1!" });
        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await WithDbAsync(db => db.BackupCodes.AnyAsync(c => c.UserId == userId)));
    }

    [Fact]
    public async Task Recovery_SetsANewVerifiedEmailAndPassword_EndsSessions_AndUsesTheCodeOnce()
    {
        var (userId, email) = await CreateAccountAsync();
        var codes = await CreateCodesAsync(userId);
        var session = await SignInAsync(email);
        var newEmail = $"moved-{Guid.NewGuid():N}@example.invalid";

        // Typed without the hyphen and in small letters.
        var typed = codes[0].Replace("-", string.Empty).ToLowerInvariant();
        using (var start = await Start(email, typed, newEmail))
            Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        Assert.Equal(newEmail, _emailService.LastRecipient);
        var emailCode = ExtractCode(_emailService.LastHtmlBody);

        using (var complete = await Complete(email, typed, newEmail, emailCode))
            Assert.Equal(HttpStatusCode.OK, complete.StatusCode);

        var account = await WithDbAsync(db => db.Users.SingleAsync(u => u.Id == userId));
        Assert.Equal(newEmail, account.Email);
        Assert.Equal(newEmail, account.UserName);
        Assert.True(account.EmailConfirmed);
        Assert.Equal(email, _emailService.LastRecipient);   // the old address is told
        using (var refresh = await RefreshAsync(session.Refresh))
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        using (var oldAccess = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            oldAccess.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.Access);
            using var response = await Client.SendAsync(oldAccess);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        await SignInAsync(newEmail, NewPassword);
        Assert.Equal(1, await WithDbAsync(db => db.AccountAuditEvents.CountAsync(a =>
            a.UserId == userId && a.EventType == AccountAuditEventTypes.AccountRecovered)));
        Assert.Equal(1, await WithDbAsync(db => db.BackupCodes.CountAsync(c => c.UserId == userId && c.UsedAt != null)));
        var log = ReadLog();
        Assert.DoesNotContain(typed, log);
        Assert.DoesNotContain(emailCode, log);
        Assert.DoesNotContain(NewPassword, log);

        // The same code does not work a second time.
        var sent = _emailService.SuccessfulSendCount;
        using (await Start(newEmail, codes[0], $"again-{Guid.NewGuid():N}@example.invalid")) { }
        Assert.Equal(sent, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task Recovery_RespondsTheSame_ForRightAndWrongDetails()
    {
        var (userId, email) = await CreateAccountAsync();
        var codes = await CreateCodesAsync(userId);
        var target = $"target-{Guid.NewGuid():N}@example.invalid";

        using var right = await Start(email, codes[0], target);
        using var wrongCode = await Start(email, "AAAAA-AAAAA", target);
        using var unknown = await Start("nobody@example.invalid", codes[0], target);

        var expected = await ComparableAsync(right);
        Assert.Equal(expected, await ComparableAsync(wrongCode));
        Assert.Equal(expected, await ComparableAsync(unknown));

        using var completeWrong = await Complete(email, "AAAAA-AAAAA", target, "123456");
        using var completeUnknown = await Complete("nobody@example.invalid", codes[0], target, "123456");
        Assert.Equal(await ComparableAsync(completeUnknown), await ComparableAsync(completeWrong));
    }

    [Fact]
    public async Task WrongRecoveryCodes_LockTheAccountAfterFive()
    {
        var (userId, email) = await CreateAccountAsync();
        var codes = await CreateCodesAsync(userId);
        for (var attempt = 1; attempt <= 5; attempt++)
            (await Start(email, "AAAAA-AAAAA", "target@example.invalid")).Dispose();

        // Even the right code is refused while the account is locked.
        using (await Start(email, codes[0], "target@example.invalid")) { }
        Assert.Equal(0, _emailService.SuccessfulSendCount);
        Assert.True(await WithDbAsync(db => db.Users.AnyAsync(u => u.Id == userId && u.LockoutEnd != null)));
    }

    [Fact]
    public async Task CreatingNewCodes_VoidsTheOldOnes()
    {
        var (userId, email) = await CreateAccountAsync();
        var old = await CreateCodesAsync(userId);
        var fresh = await CreateCodesAsync(userId);

        using (await Start(email, old[0], "target@example.invalid")) { }
        Assert.Equal(0, _emailService.SuccessfulSendCount);
        using (await Start(email, fresh[0], "target@example.invalid")) { }
        Assert.Equal(1, _emailService.SuccessfulSendCount);
        Assert.Equal(10, await WithDbAsync(db => db.BackupCodes.CountAsync(c => c.UserId == userId)));
    }

    [Fact]
    public async Task Recovery_CannotTakeAnAddressThatHasAnAccount()
    {
        var (userId, email) = await CreateAccountAsync();
        var codes = await CreateCodesAsync(userId);
        var (_, other) = await CreateAccountAsync();

        using (await Start(email, codes[0], other)) { }
        Assert.DoesNotContain("<strong>", _emailService.LastHtmlBody);
        using var complete = await Complete(email, codes[0], other, "123456");

        Assert.Equal(HttpStatusCode.BadRequest, complete.StatusCode);
        Assert.False(await WithDbAsync(db => db.BackupCodes.AnyAsync(c => c.UserId == userId && c.UsedAt != null)));
    }

    [Fact]
    public async Task Recovery_NeedsTheEmailedCodeForThatAddress()
    {
        var (userId, email) = await CreateAccountAsync();
        var codes = await CreateCodesAsync(userId);
        using (await Start(email, codes[0], "first@example.invalid")) { }
        var emailCode = ExtractCode(_emailService.LastHtmlBody);

        using var elsewhere = await Complete(email, codes[0], "second@example.invalid", emailCode);
        Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);
        using var wrong = await Complete(email, codes[0], "first@example.invalid", WrongCode(emailCode));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(email, await WithDbAsync(db => db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync()));
    }

    private async Task<string[]> CreateCodesAsync(int userId)
    {
        using var request = AuthorizedRequestAs(userId, HttpMethod.Post, "/api/me/backup-codes");
        request.Content = JsonContent.Create(new { currentPassword = AccountPassword });
        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("codes").EnumerateArray().Select(c => c.GetString()!).ToArray();
    }

    [Theory]
    [InlineData("/api/auth/forgot-password")]
    [InlineData("/api/auth/recover/start")]
    [InlineData("/api/auth/resend-verification")]
    public async Task RequestsThatEmail_AnswerWithoutWaitingForTheMailServer_ForKnownAndUnknownAddressesAlike(string path)
    {
        var (userId, email) = await CreateAccountAsync();
        var codes = await CreateCodesAsync(userId);
        if (path.EndsWith("resend-verification", StringComparison.Ordinal))
            await WithDbAsync(db => db.Users.Where(u => u.Id == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.EmailConfirmed, false)));
        var newEmail = $"moved-{Guid.NewGuid():N}@example.invalid";
        object Body(string address) => new { email = address, backupCode = codes[0], newEmail };

        // A mail server that never answers. A request that sent during itself could not finish.
        _emailService.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = Factory.CreateClient();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            using var known = await client.PostAsJsonAsync(path, Body(email), limit.Token);
            using var unknown = await client.PostAsJsonAsync(path, Body($"nobody-{Guid.NewGuid():N}@example.invalid"), limit.Token);

            Assert.Equal(HttpStatusCode.OK, known.StatusCode);
            Assert.Equal(known.StatusCode, unknown.StatusCode);
            Assert.Equal(await known.Content.ReadAsStringAsync(limit.Token), await unknown.Content.ReadAsStringAsync(limit.Token));

            // The known address really was emailed, behind the answer.
            while (_emailService.SuccessfulSendCount == 0) await Task.Delay(20, limit.Token);
        }
        finally
        {
            _emailService.Gate.TrySetResult();
        }

        Assert.Equal(1, _emailService.SuccessfulSendCount);
    }

    private Task<HttpResponseMessage> Start(string email, string backupCode, string newEmail) =>
        Client.PostAsJsonAsync("/api/auth/recover/start", new { email, backupCode, newEmail });

    private Task<HttpResponseMessage> Complete(string email, string backupCode, string newEmail, string emailCode) =>
        Client.PostAsJsonAsync("/api/auth/recover/complete",
            new { email, backupCode, newEmail, emailCode, newPassword = NewPassword, confirmPassword = NewPassword });
}
