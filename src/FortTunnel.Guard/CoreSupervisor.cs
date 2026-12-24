using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FortTunnel.Guard.Native;
using FortTunnel.Guard.Service;
using FortTunnel.Native;
using Serilog;

namespace FortTunnel.Guard;

internal sealed class CoreSupervisor : ICoreSupervisor
{
    private sealed class CoreProcess : IDisposable
    {
        public CoreProcess(JobProcess process, Task[] pumps)
        {
            Process = process;
            Pumps = pumps;
        }

        public JobProcess Process { get; }

        public Task[] Pumps { get; }

        public void Dispose()
        {
            Process.Dispose();
        }
    }

    private readonly object _gate = new();
    private readonly CoreSupervisorOptions _options;
    private readonly Func<ProcessStartInfo>? _startInfoFactory;
    private readonly Func<ProcessStartInfo, JobObject, JobProcess> _processStarter;
    private readonly JobObject _job;
    private CoreProcess? _currentCore;
    private CoreLogWriter? _logWriter;
    private CancellationTokenSource? _loopCts;
    private Task? _supervisionTask;
    private Task? _stopTask;
    private DateTime _lastLogWriteErrorUtc = DateTime.MinValue;

    public CoreSupervisor(
        CoreSupervisorOptions options,
        Func<ProcessStartInfo>? startInfoFactory = null,
        Func<ProcessStartInfo, JobObject, JobProcess>? processStarter = null)
    {
        _options = options;
        _startInfoFactory = startInfoFactory;
        _processStarter = processStarter ?? StartCoreProcess;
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

    public event Action<string>? OutputLine;

    public event Action<int>? CoreExited;

    public static CoreSupervisor CreateDefault(GuardConfig config)
    {
        return new CoreSupervisor(CreateDefaultOptions(config));
    }

    internal static CoreSupervisorOptions CreateDefaultOptions(GuardConfig config)
    {
        return new CoreSupervisorOptions
        {
            CorePath = GuardConstants.CoreExecutablePath,
            ConfigPath = GuardConstants.ConfigPath,
            WorkingDirectory = GuardConstants.BaseDirectory,
            LogPath = config.CoreLog.Path,
            LogSizeLimitBytes = config.CoreLog.MaxFileSizeBytes,
            LogRetainedFiles = config.CoreLog.RetainedFiles - 1,
        };
    }

    public async Task StartAsync(CancellationToken stoppingToken)
    {
        if (!File.Exists(_options.CorePath))
        {
            throw new InvalidOperationException("cannot find fort-tunnel core executable: " + _options.CorePath);
        }
        if (!File.Exists(_options.ConfigPath))
        {
            throw new InvalidOperationException("service configuration does not exist: " + _options.ConfigPath);
        }

        try
        {
            _logWriter = new CoreLogWriter(
                _options.LogPath,
                _options.LogSizeLimitBytes,
                _options.LogRetainedFiles);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "failed to open core log file {LogPath}; core output will not be written to disk", _options.LogPath);
            _logWriter = null;
        }

        CoreProcess first = LaunchCore();
        SetCurrentCore(first);
        Log.Information("fort-tunnel core started (pid {Pid})", first.Process.Id);

        await ObserveStartupAsync(first, stoppingToken).ConfigureAwait(false);

        _loopCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        _supervisionTask = RunSupervisionAsync(_loopCts.Token);
    }

    public Task StopAsync()
    {
        lock (_gate)
        {
            _stopTask ??= StopCoreAsync();
            return _stopTask;
        }
    }

    private CoreProcess LaunchCore()
    {
        ProcessStartInfo startInfo = _startInfoFactory is null
            ? CreateStartInfo()
            : _startInfoFactory();
        JobProcess? process = null;

        try
        {
            process = _processStarter(startInfo, _job);

            try
            {
                process.StandardInput.Close();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
            }

            Task[] pumps =
            [
                PumpAsync(process.StandardOutput),
                PumpAsync(process.StandardError),
            ];
            return new CoreProcess(process, pumps);
        }
        catch
        {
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
            throw;
        }
    }

    private static JobProcess StartCoreProcess(ProcessStartInfo startInfo, JobObject job)
    {
        using LocalServiceToken token = LocalServiceToken.Create();
        return JobProcess.Start(startInfo, job, token.Handle);
    }

    private ProcessStartInfo CreateStartInfo()
    {
        ProcessStartInfo info = new()
        {
            FileName = _options.CorePath,
            WorkingDirectory = _options.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        info.ArgumentList.Add("run");
        info.ArgumentList.Add("--config");
        info.ArgumentList.Add(_options.ConfigPath);
        return info;
    }

    private async Task PumpAsync(StreamReader reader)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                WriteCoreLog(line);
                Action<string>? handler = OutputLine;
                if (handler is not null)
                {
                    try
                    {
                        handler(line);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "core output line handler failed");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    private void WriteCoreLog(string line)
    {
        CoreLogWriter? writer = _logWriter;
        if (writer is null)
        {
            return;
        }
        try
        {
            writer.WriteLine(line);
        }
        catch (Exception ex)
        {
            DateTime now = DateTime.UtcNow;
            if (now - _lastLogWriteErrorUtc >= TimeSpan.FromMinutes(1))
            {
                _lastLogWriteErrorUtc = now;
                Log.Error(ex, "failed to write core log line");
            }
        }
    }

    private async Task ObserveStartupAsync(CoreProcess core, CancellationToken stoppingToken)
    {
        DateTime deadlineUtc = DateTime.UtcNow + _options.StartupObservation;
        while (true)
        {
            if (core.Process.HasExited)
            {
                DateTime? exitTimeUtc = SafeGetExitTimeUtc(core.Process);
                bool exitedDuringStartup = exitTimeUtc is not null
                    ? exitTimeUtc.Value <= deadlineUtc
                    : DateTime.UtcNow <= deadlineUtc;
                if (!exitedDuringStartup)
                {
                    return;
                }

                await WaitForPumpsAsync(core).ConfigureAwait(false);
                ClearCurrentCore(core);
                int exitCode = SafeGetExitCode(core.Process);
                core.Dispose();
                throw new InvalidOperationException(
                    "fort-tunnel core exited during startup with code " + exitCode + "; check " + _options.LogPath);
            }

            if (DateTime.UtcNow >= deadlineUtc)
            {
                return;
            }

            try
            {
                await Task.Delay(50, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
        }
    }

    private async Task RunSupervisionAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            CoreProcess? current = GetCurrentCore();
            if (current is not null)
            {
                bool exited = await WaitForExitAsync(current, token).ConfigureAwait(false);
                if (!exited)
                {
                    return;
                }

                ClearCurrentCore(current);
                int exitCode = SafeGetExitCode(current.Process);
                current.Dispose();
                try
                {
                    CoreExited?.Invoke(exitCode);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "core exit handler failed");
                }
                Log.Warning(
                    "fort-tunnel core exited with code {ExitCode}; restarting in {Delay}",
                    exitCode,
                    _options.RestartDelay);

                if (!await DelayRestartAsync(token).ConfigureAwait(false))
                {
                    return;
                }
                continue;
            }

            try
            {
                CoreProcess next = LaunchCore();
                SetCurrentCore(next);
                Log.Information("fort-tunnel core started (pid {Pid})", next.Process.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Error(ex, "failed to start fort-tunnel core; retrying in {Delay}", _options.RestartDelay);
                if (!await DelayRestartAsync(token).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
    }

    private async Task<bool> WaitForExitAsync(CoreProcess core, CancellationToken token)
    {
        try
        {
            await core.Process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
        }

        await WaitForPumpsAsync(core).ConfigureAwait(false);
        return true;
    }

    private async Task WaitForPumpsAsync(CoreProcess core)
    {
        try
        {
            await Task.WhenAll(core.Pumps).WaitAsync(_options.StopTimeout).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or AggregateException or OperationCanceledException)
        {
        }
    }

    private async Task<bool> DelayRestartAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(_options.RestartDelay, token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task StopCoreAsync()
    {
        CancellationTokenSource? loopCts;
        Task? supervisionTask;
        lock (_gate)
        {
            loopCts = _loopCts;
            supervisionTask = _supervisionTask;
        }

        if (loopCts is not null)
        {
            try
            {
                loopCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (supervisionTask is not null)
        {
            try
            {
                await supervisionTask.WaitAsync(_options.StopTimeout).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Log.Error(ex, "core supervision task ended with an error");
            }
        }

        CoreProcess? current;
        lock (_gate)
        {
            current = _currentCore;
            _currentCore = null;
        }

        if (current is not null)
        {
            try
            {
                if (!SafeHasExited(current.Process))
                {
                    current.Process.KillTree();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
            }

            try
            {
                await current.Process.WaitForExitAsync().WaitAsync(_options.StopTimeout).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or InvalidOperationException)
            {
            }

            await WaitForPumpsAsync(current).ConfigureAwait(false);
            current.Dispose();
            Log.Information("fort-tunnel core stopped");
        }

        lock (_gate)
        {
            _loopCts?.Dispose();
            _loopCts = null;
        }

        _logWriter?.Dispose();
        _logWriter = null;
        _job.Dispose();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private CoreProcess? GetCurrentCore()
    {
        lock (_gate)
        {
            return _currentCore;
        }
    }

    private void SetCurrentCore(CoreProcess core)
    {
        lock (_gate)
        {
            _currentCore = core;
        }
    }

    private void ClearCurrentCore(CoreProcess core)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_currentCore, core))
            {
                _currentCore = null;
            }
        }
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

    private static DateTime? SafeGetExitTimeUtc(JobProcess process)
    {
        try
        {
            return process.ExitTimeUtc;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return null;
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
