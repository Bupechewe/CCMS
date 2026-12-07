namespace ComplaintManagement.Domain.Entities;

public static class ComplaintPriority
{
    public const string Low = "Low";
    public const string Normal = "Normal";
    public const string High = "High";
    public const string Urgent = "Urgent";

    public static IReadOnlyList<string> Levels { get; } = Array.AsReadOnly(new[] { Low, Normal, High, Urgent });

    public static bool TryNormalize(string? value, out string priority)
    {
        priority = value?.Trim().ToLowerInvariant() switch
        {
            "low" => Low,
            "normal" => Normal,
            "high" => High,
            "urgent" => Urgent,
            _ => string.Empty
        };
        return priority.Length > 0;
    }
}
