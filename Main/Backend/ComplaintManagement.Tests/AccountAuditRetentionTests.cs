using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class AccountAuditRetentionTests(SqlServerFixture sqlServer) : PlatformTestBase(sqlServer)
{
    [Fact]
    public async Task RecordsOlderThanTheRetentionPeriodAreRemoved_NewerOnesStay_AndTheCountIsLogged()
    {
        var settings = Factory.Services.GetRequiredService<IOptions<AccountAuditOptions>>().Value;
        Assert.Equal(1825, settings.RetentionDays);
        _clock.Freeze();
        var cutoff = _clock.GetUtcNow().UtcDateTime.AddDays(-1825);
        await SeedAsync(("Old", cutoff.AddDays(-400)), ("JustExpired", cutoff.AddSeconds(-1)),
            ("OnTheEdge", cutoff), ("Recent", cutoff.AddDays(1800)));

        await Worker(settings).RunOnceAsync(Ct);

        Assert.Equal(["OnTheEdge", "Recent"], await RemainingAsync());
        await Task.Delay(500, Ct);
        Assert.Contains("Account audit retention removed 2 records older than 1825 days.", ReadLog());
    }

    [Fact]
    public async Task ARetentionOfZeroKeepsEverything()
    {
        await SeedAsync(("Old", DateTime.UtcNow.AddYears(-20)));

        await Worker(new AccountAuditOptions { RetentionDays = 0 }).RunOnceAsync(Ct);

        Assert.Equal(["Old"], await RemainingAsync());
    }

    private AccountAuditRetentionWorker Worker(AccountAuditOptions options) => new(
        Factory.Services.GetRequiredService<IServiceScopeFactory>(), _clock, Options.Create(options),
        Factory.Services.GetRequiredService<ILogger<AccountAuditRetentionWorker>>(),
        Factory.Services.GetRequiredService<JobMonitor>());

    private Task<int> SeedAsync(params (string Type, DateTime At)[] events) => Db(async db =>
    {
        await db.AccountAuditEvents.ExecuteDeleteAsync(Ct);
        db.AccountAuditEvents.AddRange(events.Select(e => new AccountAuditEvent { EventType = e.Type, OccurredAt = e.At }));
        return await db.SaveChangesAsync(Ct);
    });

    private Task<List<string>> RemainingAsync() =>
        Db(db => db.AccountAuditEvents.OrderBy(e => e.OccurredAt).Select(e => e.EventType).ToListAsync(Ct));
}
