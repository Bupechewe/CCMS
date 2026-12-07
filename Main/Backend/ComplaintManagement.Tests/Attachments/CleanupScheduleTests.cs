using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Infrastructure.Attachments;
using Xunit;

namespace ComplaintManagement.Tests.Attachments;

public sealed class CleanupScheduleTests
{
    [Fact]
    public void MissingSettings_LeaveBothJobsOff()
    {
        Assert.Null(new AttachmentStorageOptions().CleanupInterval());
        Assert.Null(new AnonymousRetentionOptions().CleanupInterval());
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(-1, 6)]
    [InlineData(30, 0)]
    public void ZeroOrNegativeValue_TurnsAttachmentCleanupOff(int retentionDays, int hours) =>
        Assert.Null(new AttachmentStorageOptions
        {
            RetentionDays = retentionDays, PurgeIntervalHours = hours
        }.CleanupInterval());

    [Fact]
    public void ConfiguredSchedules_AreUsed()
    {
        Assert.Equal(TimeSpan.FromHours(6),
            new AttachmentStorageOptions { RetentionDays = 30, PurgeIntervalHours = 6 }.CleanupInterval());
        Assert.Equal(TimeSpan.FromMinutes(60),
            new AnonymousRetentionOptions { IntervalMinutes = 60 }.CleanupInterval());
    }
}
