using System.Globalization;
using ComplaintManagement.Application.Services.Reporting;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ComplaintManagement.Infrastructure.Reporting;

/// <summary>
/// Lays out the report document and nothing else: it is given no complaint, so it cannot show subjects,
/// descriptions, messages or internal notes.
/// </summary>
public sealed class PdfReportWriter : IReportWriter
{
    public string Format => "pdf";
    public string ContentType => "application/pdf";

    public byte[] Write(ReportDocument document) => Document.Create(container => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(36);
        page.DefaultTextStyle(style => style.FontSize(10).FontColor(Colors.Black));
        page.Header().PaddingBottom(12).Column(header =>
        {
            header.Item().Text(document.Title).FontSize(16).Bold();
            header.Item().Text(document.OrganizationName).FontSize(11);
        });
        page.Content().Column(content =>
        {
            content.Spacing(14);
            foreach (var section in document.Sections)
                content.Item().Table(table => Fill(table, section));
        });
        page.Footer().AlignCenter().Text(text =>
        {
            text.Span("Page ");
            text.CurrentPageNumber();
            text.Span(" of ");
            text.TotalPages();
        });
    })).GeneratePdf();

    private static void Fill(TableDescriptor table, ReportSection section)
    {
        table.ColumnsDefinition(columns =>
        {
            columns.RelativeColumn(2);
            for (var column = 1; column < section.Columns.Count; column++) columns.RelativeColumn();
        });
        table.Header(header =>
        {
            foreach (var name in section.Columns)
                header.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text(name).Bold();
        });
        if (section.Rows.Count == 0)
            table.Cell().ColumnSpan((uint)section.Columns.Count).Padding(4).Text("No data in this period.");
        foreach (var row in section.Rows)
            for (var column = 0; column < section.Columns.Count; column++)
                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4)
                    .Text(column < row.Count ? Text(row[column]) : string.Empty);
    }

    private static string Text(object? value) => value switch
    {
        double number => number.ToString("0.##", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };
}
