using System.Text.RegularExpressions;

namespace ComplaintManagement.Application.Common.Helpers;

/// <summary>Removes values that may identify a person or grant access before untrusted text reaches a log.</summary>
public static partial class LogScrubber
{
    public static string Scrub(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        // Bound the work first, then flatten line breaks so a caller cannot forge log lines.
        var text = value.Length > maximumLength * 4 ? value[..(maximumLength * 4)] : value;
        text = ControlCharacters().Replace(text, " ");
        text = QueryAndFragment().Replace(text, "");
        text = Bearer().Replace(text, "[redacted]");
        text = Email().Replace(text, "[email]");
        text = ComplaintReference().Replace(text, "[reference]");
        text = LongToken().Replace(text, "[redacted]");
        text = QuotedText().Replace(text, "[text]");
        text = LongNumber().Replace(text, "[number]");
        text = text.Trim();
        return text.Length > maximumLength ? text[..maximumLength] : text;
    }

    [GeneratedRegex(@"[\p{Cc}  ]+")]
    private static partial Regex ControlCharacters();

    [GeneratedRegex(@"[?#]\S*=\S*")]
    private static partial Regex QueryAndFragment();

    [GeneratedRegex(@"Bearer\s+\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Bearer();

    [GeneratedRegex(@"[^\s/<>()""'=:,;]+@[^\s/<>()""'=:,;]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"CMP-[0-9A-Fa-f]{6,}")]
    private static partial Regex ComplaintReference();

    // Tokens: long runs containing a digit, or very long runs of any kind.
    [GeneratedRegex(@"(?=[A-Za-z_+=\-.]*\d)[A-Za-z0-9_+=\-.]{20,}|[A-Za-z0-9_+=\-]{32,}")]
    private static partial Regex LongToken();

    // Parser errors quote the text they failed on, which can be anything the user typed.
    [GeneratedRegex(@"""[^""]*""|'[^']{40,}'")]
    private static partial Regex QuotedText();

    [GeneratedRegex(@"\d{4,}")]
    private static partial Regex LongNumber();
}
