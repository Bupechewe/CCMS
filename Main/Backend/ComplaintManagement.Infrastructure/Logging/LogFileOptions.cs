namespace ComplaintManagement.Infrastructure.Logging;

/// <summary>Where the plain-text log files go and how long they are kept. Section "LogFiles".</summary>
public sealed class LogFileOptions
{
    public const string Section = "LogFiles";

    /// <summary>Relative paths start at the API content root. An empty value turns file logging off.</summary>
    public string Path { get; set; } = "logs/ccms-.log";

    /// <summary>Number of rolled files kept (one a day, more when a file reaches its size limit).</summary>
    public int RetainedFileCount { get; set; } = 14;

    public int MaxFileSizeMb { get; set; } = 20;
}
