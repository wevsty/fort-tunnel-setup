using System;

namespace FortTunnel.Guard;

internal sealed record CoreSupervisorOptions
{
    public required string CorePath { get; init; }

    public required string ConfigPath { get; init; }

    public required string WorkingDirectory { get; init; }

    public required string LogPath { get; init; }

    public TimeSpan RestartDelay { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan StartupObservation { get; init; } = TimeSpan.FromMilliseconds(500);

    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public long LogSizeLimitBytes { get; init; } = 5 * 1024 * 1024;

    public int LogRetainedFiles { get; init; } = 0;
}
