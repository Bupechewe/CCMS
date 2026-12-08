using System.Globalization;
using System.Text;
using ComplaintManagement.Application.Common;

namespace ComplaintManagement.Application.Services.Reporting;

/// <summary>UTF-8 with a byte order mark and Windows line ends, so that spreadsheet programs read names correctly.</summary>
public sealed class CsvReportWriter : IReportWriter
{
    public string Format => "csv";
    public string ContentType => "text/csv; charset=utf-8";

    public byte[] Write(ReportDocument document)
    {
        var lines = new List<string>();
        foreach (var section in document.Sections)
        {
            if (lines.Count > 0) lines.Add(string.Empty);
            lines.Add(Line(section.Columns));
            lines.AddRange(section.Rows.Select(Line));
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(string.Join("\r\n", lines))];
    }

    private static string Line(IEnumerable<object?> cells) => string.Join(',', cells.Select(Cell));

    private static string Cell(object? value)
    {
        var text = value is string s
            ? SpreadsheetSafety.Neutralize(s)
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        return $"\"{text.Replace("\"", "\"\"")}\"";
    }
}
