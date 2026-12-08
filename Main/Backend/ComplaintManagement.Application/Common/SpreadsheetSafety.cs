namespace ComplaintManagement.Application.Common;

/// <summary>Stops text from being read as a formula when an export is opened in a spreadsheet.</summary>
public static class SpreadsheetSafety
{
    // The ASCII signs and their full-width forms, which some spreadsheet programs also accept.
    private const string FormulaStarts = "=+-@\uFF1D\uFF0B\uFF0D\uFF20";

    public static string Neutralize(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var first = 0;
        while (first < value.Length && (char.IsWhiteSpace(value[first]) || char.IsControl(value[first]))) first++;
        var dangerous = value[0] is '\t' or '\r' or '\n' ||
            (first < value.Length && FormulaStarts.Contains(value[first]));
        return dangerous ? "'" + value : value;
    }
}
