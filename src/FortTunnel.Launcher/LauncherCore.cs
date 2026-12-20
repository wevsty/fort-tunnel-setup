using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace FortTunnel.Launcher;

internal sealed record CoreExitInfo(int RunId, int ExitCode, bool StopRequested);

internal sealed class LauncherCore : IDisposable
{
    private sealed class RunState
    {
        public RunState(int id, Process process)
        {
            Id = id;
            Process = process;
        }

        public int Id { get; }

        public Process Process { get; }

        public bool StopRequested { get; set; }

        public bool ExitReported { get; set; }
    }

    private readonly object _gate = new();
    private readonly string? _corePathOverride;
    private readonly Func<string, string, ProcessStartInfo>? _startInfoFactory;
    private readonly JobObject _job;
    private RunState? _current;
    private int _nextRunId;
    private bool _disposed;

    public LauncherCore(
        string? corePathOverride = null,
        Func<string, string, ProcessStartInfo>? startInfoFactory = null)
    {
        _corePathOverride = corePathOverride;
        _startInfoFactory = startInfoFactory;
        _job = new JobObject();
    }

    public event Action<int, string>? OutputReceived;

    public event Action<CoreExitInfo>? ProcessExited;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                if (_current is null)
                {
                    return false;
                }
                return !SafeHasExited(_current.Process);
            }
        }
    }

    public int Start(string configPath)
    {
        string normalizedConfig = LauncherPaths.ValidateConfigPath(configPath);
        string corePath = ResolveCorePath();
        string? workingDirectory = Path.GetDirectoryName(normalizedConfig);
        if (string.IsNullOrEmpty(workingDirectory))
        {
            throw new InvalidOperationException("cannot determine the configuration directory");
        }

        ProcessStartInfo startInfo = _startInfoFactory is null
            ? CreateStartInfo(corePath, workingDirectory, normalizedConfig)
            : _startInfoFactory(corePath, normalizedConfig);
        Process process = new()
        {
            StartInfo = startInfo,
        };

        int runId;
        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LauncherCore));
            }
            if (_current is not null)
            {
                throw new InvalidOperationException("fort-tunnel is already running");
            }
            _nextRunId++;
            runId = _nextRunId;
            _current = new RunState(runId, process);
        }

        try
        {
            process.EnableRaisingEvents = true;
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    OutputReceived?.Invoke(runId, e.Data);
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    OutputReceived?.Invoke(runId, e.Data);
                }
            };
            process.Exited += (_, _) => OnProcessExited(process, runId);

            if (!process.Start())
            {
                throw new InvalidOperationException("failed to start fort-tunnel");
            }

            _job.Assign(process);

            try
            {
                process.StandardInput.Close();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return runId;
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                if (_current is not null && ReferenceEquals(_current.Process, process))
                {
                    _current = null;
                }
            }
            try
            {
                if (!SafeHasExited(process))
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception)
            {
            }
            process.Dispose();

            if (ex is InvalidOperationException or Win32Exception or IOException)
            {
                throw new InvalidOperationException("failed to start " + corePath + ": " + ex.Message, ex);
            }
            throw;
        }
    }

    public bool Stop()
    {
        RunState? run;
        lock (_gate)
        {
            run = _current;
            if (run is null)
            {
                return false;
            }
            run.StopRequested = true;
        }

        try
        {
            if (!SafeHasExited(run.Process))
            {
                run.Process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException ex) when (SafeHasExited(run.Process))
        {
            _ = ex;
        }
        catch (Win32Exception ex) when (SafeHasExited(run.Process))
        {
            _ = ex;
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException("failed to stop fort-tunnel: " + ex.Message, ex);
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException("failed to stop fort-tunnel: " + ex.Message, ex);
        }

        if (!run.Process.WaitForExit(5000))
        {
            throw new InvalidOperationException("timed out waiting for fort-tunnel to exit");
        }

        int exitCode;
        try
        {
            exitCode = run.Process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            exitCode = -1;
        }

        CompleteRun(run.Id, run.Process, exitCode);
        return true;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
        }

        try
        {
            Stop();
        }
        catch (Exception)
        {
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        _job.Dispose();
    }

    private string ResolveCorePath()
    {
        if (!string.IsNullOrWhiteSpace(_corePathOverride))
        {
            if (!File.Exists(_corePathOverride))
            {
                throw new InvalidOperationException("cannot find " + _corePathOverride);
            }
            return _corePathOverride;
        }
        return LauncherPaths.FindTunnelBinary(LauncherPaths.LauncherDirectory());
    }

    private static ProcessStartInfo CreateStartInfo(string corePath, string workingDirectory, string configPath)
    {
        ProcessStartInfo info = new()
        {
            FileName = corePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (string argument in LauncherArguments.BuildTunnelArgs(configPath))
        {
            info.ArgumentList.Add(argument);
        }
        return info;
    }

    private void OnProcessExited(Process process, int runId)
    {
        try
        {
            // Wait until asynchronous output event handlers have drained the pipes.
            process.WaitForExit();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
        }

        int exitCode;
        try
        {
            exitCode = process.ExitCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            exitCode = -1;
        }

        CompleteRun(runId, process, exitCode);
    }

    private void CompleteRun(int runId, Process process, int exitCode)
    {
        CoreExitInfo? info = null;
        lock (_gate)
        {
            RunState? run = _current;
            if (run is null || run.Id != runId || !ReferenceEquals(run.Process, process) || run.ExitReported)
            {
                return;
            }
            run.ExitReported = true;
            _current = null;
            info = new CoreExitInfo(runId, exitCode, run.StopRequested);
        }

        ProcessExited?.Invoke(info);
    }

    private static bool SafeHasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return true;
        }
    }
}
