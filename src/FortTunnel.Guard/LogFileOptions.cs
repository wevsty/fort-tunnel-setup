namespace FortTunnel.Guard;

internal sealed record LogFileOptions
{
    public required string Path { get; init; }

    public required long MaxFileSizeBytes { get; init; }

    /// <summary>
    /// Maximum number of log files retained, including the active log file.
    /// </summary>
    public required int RetainedFiles { get; init; }
}
