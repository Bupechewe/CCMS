using ComplaintManagement.Application.Configuration;

namespace ComplaintManagement.Application.Common;

/// <summary>Day boundaries for reports and queue filters follow the configured reporting time zone.</summary>
public static class ReportingTime
{
    public static TimeZoneInfo Zone(ReportingOptions options)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(options.TimeZoneId); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
        catch (InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }

    public static DateOnly Today(TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));

    /// <summary>The UTC instant at which the given local calendar day starts.</summary>
    public static DateTime LocalMidnightUtc(DateOnly day, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(local, zone), DateTimeKind.Utc);
    }
}
