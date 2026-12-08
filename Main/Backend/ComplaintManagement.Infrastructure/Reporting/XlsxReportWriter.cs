using ClosedXML.Excel;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Services.Reporting;

namespace ComplaintManagement.Infrastructure.Reporting;

public sealed class XlsxReportWriter : IReportWriter
{
    public string Format => "xlsx";
    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public byte[] Write(ReportDocument document)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Report");
        var row = 1;
        foreach (var section in document.Sections)
        {
            for (var column = 0; column < section.Columns.Count; column++)
                Set(sheet.Cell(row, column + 1), section.Columns[column]);
            sheet.Range(row, 1, row, section.Columns.Count).Style.Font.Bold = true;
            row++;
            foreach (var cells in section.Rows)
            {
                for (var column = 0; column < cells.Count; column++)
                    Set(sheet.Cell(row, column + 1), cells[column]);
                row++;
            }
            row++;
        }
        // Fixed widths: measuring text would need the fonts of whichever machine runs the server.
        sheet.Column(1).Width = 36;
        sheet.Columns(2, 4).Width = 24;
        sheet.Column(2).Style.Alignment.WrapText = true;

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    // Values are stored as values, never as formulas, and text that looks like one is also neutralized.
    private static void Set(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null: break;
            case int number: cell.Value = number; break;
            case double number: cell.Value = number; break;
            default: SetText(cell, value.ToString()); break;
        }
    }

    // The library takes a leading apostrophe as its own "this is text" mark and drops it. A second one keeps ours
    // in the stored value, so the text stays harmless when the sheet is saved on as CSV.
    private static void SetText(IXLCell cell, string? value)
    {
        var safe = SpreadsheetSafety.Neutralize(value);
        cell.Value = safe.StartsWith('\'') ? "'" + safe : safe;
    }
}
