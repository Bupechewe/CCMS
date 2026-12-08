using System.Text;
using Microsoft.Data.SqlClient;
using Serilog.Core;
using Serilog.Events;

namespace ComplaintManagement.Infrastructure.Logging;

/// <summary>
/// Describes an exception by type, SQL error number and stack trace only. Exception messages are left out
/// because they can carry personal data, for example the duplicated value in a unique-key violation.
/// </summary>
public sealed class ExceptionSummaryEnricher : ILogEventEnricher
{
    public const string PropertyName = "ExceptionSummary";

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        if (logEvent.Exception is null) return;
        logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty(PropertyName, Describe(logEvent.Exception)));
    }

    public static string Describe(Exception exception)
    {
        var text = new StringBuilder();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            text.Append(current == exception ? "" : "Caused by ").Append(current.GetType().FullName);
            if (current is SqlException sql) text.Append(" (SQL error ").Append(sql.Number).Append(')');
            text.AppendLine();
            if (current.StackTrace is { } stack) text.AppendLine(stack);
        }

        return text.ToString();
    }
}
