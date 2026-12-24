using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FortTunnel.Guard;
using FortTunnel.Guard.Service;
using FortTunnel.Native;
using Xunit;

namespace FortTunnel.Guard.Tests;

public sealed class GuardConstantsTests
{
    [Fact]
    public void ServiceIdentityMatchesInstallerContract()
    {
        Assert.Equal("fort-tunnel", GuardConstants.ServiceName);
        Assert.Equal("fort-tunnel services", GuardConstants.ServiceDisplayName);
    }

    [Fact]
    public void ConfigurationAndLogPathsLiveUnderInstallDirectory()
    {
        string baseDirectory = GuardConstants.BaseDirectory;
        Assert.Equal(
            Path.Combine(baseDirectory, "services", "service.yaml"),
            GuardConstants.ConfigPath);
        Assert.Equal(
            Path.Combine(baseDirectory, "services", "logs"),
            GuardConstants.LogsDirectory);
        Assert.Equal(
            Path.Combine(baseDirectory, "services", "logs", "guard.log"),
            GuardConstants.GuardLogPath);
        Assert.Contains(GuardConstants.ConfigPath, GuardConstants.ServiceDescription, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(GuardConstants.Version));
    }
}

public sealed class GuardWorkerTests
{
    [Fact]
    public async Task WorkerStartsAndStopsSupervisor()
    {
        FakeSupervisor supervisor = new();
        using GuardWorker worker = new(GuardConfig.CreateDefault(), _ => supervisor);

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        Task stopTask = worker.StopAsync(CancellationToken.None);
        await stopTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(supervisor.Started);
        Assert.True(supervisor.Stopped);
    }

    [Fact]
    public async Task WorkerDoesNotInitializeFirewallWhenWfpDisabled()
    {
        string path = Path.Combine(Path.GetTempPath(), "ft-worker-wfp-" + Guid.NewGuid().ToString("N") + ".yaml");
        File.WriteAllText(path, "version: 1\nwfp:\n  enabled: false\n");
        GuardConfig config;
        try
        {
            config = GuardConfig.Load(path);
        }
        finally
        {
            File.Delete(path);
        }

        FakeSupervisor supervisor = new();
        int firewallFactoryCalls = 0;
        using GuardWorker worker = new(
            config,
            _ => supervisor,
            _ =>
            {
                firewallFactoryCalls++;
                return null;
            });

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(supervisor.Started);
        Assert.True(supervisor.Stopped);
        Assert.Equal(0, firewallFactoryCalls);
    }

    private sealed class FakeSupervisor : ICoreSupervisor
    {
        public event Action<string>? OutputLine
        {
            add { }
            remove { }
        }

        public event Action<int>? CoreExited
        {
            add { }
            remove { }
        }

        public bool Started { get; private set; }

        public bool Stopped { get; private set; }

        public Task StartAsync(CancellationToken stoppingToken)
        {
            Started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            Stopped = true;
            return Task.CompletedTask;
        }
    }
}

public sealed class CoreLogWriterTests
{
    [Fact]
    public void RotatesFilesAndKeepsNewestLines()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ft-core-log-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "fort-tunnel.log");
            using (CoreLogWriter writer = new(path, maxBytes: 40, retainedFiles: 2))
            {
                for (int i = 0; i < 12; i++)
                {
                    writer.WriteLine("line-" + i);
                }
            }

            string current = File.ReadAllText(path);
            string previous = File.ReadAllText(path + ".1");
            Assert.Contains("line-11", current, StringComparison.Ordinal);
            Assert.Contains("line-9", previous, StringComparison.Ordinal);
            Assert.True(File.Exists(path + ".2"));
            string all = string.Join(
                "\n",
                new[] { current, previous, File.ReadAllText(path + ".2") });
            for (int i = 0; i < 12; i++)
            {
                Assert.Contains("line-" + i, all, StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

public sealed class CoreSupervisorTests
{
    [Fact]
    public async Task CapturesCoreOutputAndStopsProcess()
    {
        using SupervisorHarness harness = new(
            Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            "/d /c \"echo stdout-line & echo stderr-line 1>&2 & for /L %i in (1,1,50000000) do @rem\"");
        try
        {
            await harness.Supervisor.StartAsync(CancellationToken.None);
            Assert.True(
                await harness.WaitForLineAsync("stdout-line", TimeSpan.FromSeconds(10)),
                "stdout line was not emitted");
            Assert.True(
                await harness.WaitForLineAsync("stderr-line", TimeSpan.FromSeconds(10)),
                "stderr line was not emitted");
        }
        finally
        {
            await harness.Supervisor.StopAsync();
        }

        string log = harness.ReadLog();
        Assert.Contains("stdout-line", log, StringComparison.Ordinal);
        Assert.Contains("stderr-line", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RestartsCoreAfterUnexpectedExit()
    {
        using SupervisorHarness harness = new(
            Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            "/d /c \"echo run-line & for /L %i in (1,1,2000000) do @rem & exit /b 7\"",
            restartDelay: TimeSpan.FromMilliseconds(100));
        try
        {
            await harness.Supervisor.StartAsync(CancellationToken.None);

            DateTime deadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < deadline)
            {
                if (harness.Lines.Count(line => line.Contains("run-line", StringComparison.Ordinal)) >= 2)
                {
                    return;
                }
                await Task.Delay(50);
            }

            Assert.Fail("core was not restarted after an unexpected exit");
        }
        finally
        {
            await harness.Supervisor.StopAsync();
        }
    }

    [Fact]
    public async Task StartupExitFailsStartAsync()
    {
        using SupervisorHarness harness = new(
            Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            "/d /c \"echo fail-line & exit /b 5\"");
        try
        {
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => harness.Supervisor.StartAsync(CancellationToken.None));

            Assert.Contains("exited during startup with code 5", error.Message, StringComparison.Ordinal);
            Assert.Contains("fail-line", harness.ReadLog(), StringComparison.Ordinal);
        }
        finally
        {
            await harness.Supervisor.StopAsync();
        }
    }

    private sealed class SupervisorHarness : IDisposable
    {
        private readonly string _directory;
        private readonly object _gate = new();

        public SupervisorHarness(string fileName, string arguments, TimeSpan? restartDelay = null)
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "ft-core-supervisor-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            string configPath = Path.Combine(_directory, "service.yaml");
            File.WriteAllText(configPath, "listen: {}\n");
            LogPath = Path.Combine(_directory, "logs", "fort-tunnel.log");

            CoreSupervisorOptions options = new()
            {
                CorePath = fileName,
                ConfigPath = configPath,
                WorkingDirectory = _directory,
                LogPath = LogPath,
                RestartDelay = restartDelay ?? TimeSpan.FromMilliseconds(100),
                StartupObservation = TimeSpan.FromMilliseconds(300),
                StopTimeout = TimeSpan.FromSeconds(5),
            };
            Supervisor = new CoreSupervisor(
                options,
                () => new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    WorkingDirectory = _directory,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = new UTF8Encoding(false),
                    StandardErrorEncoding = new UTF8Encoding(false),
                },
                (startInfo, job) => JobProcess.Start(startInfo, job));
            Supervisor.OutputLine += line =>
            {
                lock (_gate)
                {
                    Lines.Add(line);
                }
            };
        }

        public CoreSupervisor Supervisor { get; }

        public string LogPath { get; }

        public ConcurrentBag<string> Lines { get; } = new();

        public async Task<bool> WaitForLineAsync(string expected, TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                lock (_gate)
                {
                    if (Lines.Any(line => line.Contains(expected, StringComparison.Ordinal)))
                    {
                        return true;
                    }
                }
                await Task.Delay(25);
            }
            return false;
        }

        public string ReadLog()
        {
            try
            {
                using FileStream stream = new(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using StreamReader reader = new(stream, Encoding.UTF8);
                return reader.ReadToEnd();
            }
            catch (IOException)
            {
                return string.Empty;
            }
        }

        public void Dispose()
        {
            Supervisor.StopAsync().GetAwaiter().GetResult();
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}

