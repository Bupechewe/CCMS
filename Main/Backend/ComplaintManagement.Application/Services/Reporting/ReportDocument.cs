namespace ComplaintManagement.Application.Services.Reporting;

/// <summary>
/// What an exported report holds, the same for every format. Cells are text, whole numbers, decimals or empty.
/// </summary>
public sealed record ReportDocument(string Title, string OrganizationName, IReadOnlyList<ReportSection> Sections)
{
    public int RowCount => Sections.Sum(section => section.Rows.Count);
}

public sealed record ReportSection(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows);

/// <summary>Writes a report in one file format.</summary>
public interface IReportWriter
{
    /// <summary>The name used in the request, which is also the file extension.</summary>
    string Format { get; }
    string ContentType { get; }
    byte[] Write(ReportDocument document);
}
