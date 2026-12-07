namespace ComplaintManagement.Application.Configuration;

/// <summary>Reporting settings. Report date ranges and daily counts follow this time zone.</summary>
public sealed class ReportingOptions
{
    /// <summary>IANA or Windows time zone id. Zambia has no daylight saving time.</summary>
    public string TimeZoneId { get; set; } = "Africa/Lusaka";
}
