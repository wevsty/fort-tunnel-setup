using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FortTunnel.Native;

namespace FortTunnel.Launcher;

internal sealed record CoreExitInfo(int RunId, int ExitCode, bool StopRequested);

internal sealed class LauncherCore : IDisposable
{
    private sealed class RunState
    {
        public RunState(int id, JobProcess process)
        {
            Id = id;
            Process = process;
        }

        public int Id { get; }

        public JobProcess Process { get; }

        public bool StopRequested { get; set; }

        public bool ExitReported { get; set; }
    }

    private readonly object _gate = new();
    private readonly string? _corePathOverride;
    private readonly Func<string, string, ProcessStartInfo>? _startInfoFactory;
    private readonly JobObject _job;
    private RunState? _current;
    private int _nextRunId;
    private bool _starting;
    private bool _disposed;

    public LauncherCore(
        string? corePathOverride = null,
        Func<string, string, ProcessStartInfo>? startInfoFactory = null)
    {
        _corePathOverride = corePathOverride;
        _startInfoFactory = startInfoFactory;
        JobObject job = new();
        try
        {
            job.EnableKillOnJobClose();
            job.SetActiveProcessLimit(1);
        }
        catch
        {
            job.Dispose();
            throw;
        }
        _job = job;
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

        int runId;
        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LauncherCore));
            }
            if (_current is not null || _starting)
            {
                throw new InvalidOperationException("fort-tunnel is already running");
            }
            _starting = true;
            _nextRunId++;
            runId = _nextRunId;
        }

        JobProcess? process = null;
        try
        {
            process = JobProcess.Start(startInfo, _job);

            try
            {
                process.StandardInput.Close();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(LauncherCore));
                }
                _current = new RunState(runId, process);
                _starting = false;
            }

            Task outputPump = PumpLinesAsync(process.StandardOutput, runId);
            Task errorPump = PumpLinesAsync(process.StandardError, runId);
            _ = WatchProcessAsync(process, runId, outputPump, errorPump);
            return runId;
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _starting = false;
                if (_current is not null && ReferenceEquals(_current.Process, process))
                {
                    _current = null;
                }
            }
            if (process is not null)
            {
                try
                {
                    if (!SafeHasExited(process))
                    {
                        process.KillTree();
                    }
                }
                catch (Exception)
                {
                }
                process.Dispose();
            }

            if (ex is ObjectDisposedException)
            {
                throw;
            }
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

        JobProcess process = run.Process;
        try
        {
            if (!SafeHasExited(process))
            {
                process.KillTree();
            }
        }
        catch (InvalidOperationException ex) when (SafeHasExited(process))
        {
            _ = ex;
        }
        catch (Win32Exception ex) when (SafeHasExited(process))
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

        if (!SafeHasExited(process) && !process.WaitForExit(5000))
        {
            throw new InvalidOperationException("timed out waiting for fort-tunnel to exit");
        }

        int exitCode = SafeGetExitCode(process);
        CompleteRun(run.Id, process, exitCode);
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

    private async Task PumpLinesAsync(StreamReader reader, int runId)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                OutputReceived?.Invoke(runId, line);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    private async Task WatchProcessAsync(
        JobProcess process,
        int runId,
        Task outputPump,
        Task errorPump)
    {
        try
        {
            try
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
            }

            try
            {
                await Task.WhenAll(outputPump, errorPump).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            int exitCode = SafeGetExitCode(process);
            CompleteRun(runId, process, exitCode);
        }
        finally
        {
            process.Dispose();
        }
    }

    private void CompleteRun(int runId, JobProcess process, int exitCode)
    {
        CoreExitInfo? info = null;
        lock (_gate)
        {
            RunState? run = _current;
            if (run is null ||
                run.Id != runId ||
                !ReferenceEquals(run.Process, process) ||
                run.ExitReported)
            {
                return;
            }
            run.ExitReported = true;
            _current = null;
            info = new CoreExitInfo(runId, exitCode, run.StopRequested);
        }

        ProcessExited?.Invoke(info);
    }

    private static int SafeGetExitCode(JobProcess process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return -1;
        }
    }

    private static bool SafeHasExited(JobProcess process)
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
