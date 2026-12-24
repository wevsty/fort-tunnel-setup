using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FortTunnel.Launcher;
using Xunit;

namespace FortTunnel.Launcher.Tests;

public sealed class LauncherCoreTests
{
    [Fact]
    public void StartCapturesOutputAndStopReportsRequestedExit()
    {
        using CoreHarness harness = new(
            Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            "/d /c \"echo stdout-line & echo stderr-line 1>&2 & for /L %i in (1,1,50000000) do @rem\"");

        int runId = harness.Core.Start(harness.ConfigPath);
        Assert.True(runId > 0);
        Assert.True(
            harness.WaitForLines("stdout-line", "stderr-line"),
            "lines=" + string.Join("|", harness.Snapshot()) + " running=" + harness.Core.IsRunning);
        Assert.True(harness.Core.IsRunning);

        Assert.True(harness.Core.Stop());
        CoreExitInfo exit = harness.WaitForExit();

        Assert.Equal(runId, exit.RunId);
        Assert.True(exit.StopRequested);
        Assert.False(harness.Core.IsRunning);
    }

    [Fact]
    public void UnexpectedExitReportsExitCodeAndKeepsOutput()
    {
        using CoreHarness harness = new(
            Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            "/d /c \"echo before-exit & echo exit-stderr 1>&2 & exit /b 7\"");

        int runId = harness.Core.Start(harness.ConfigPath);
        CoreExitInfo exit = harness.WaitForExit();
        Assert.True(
            harness.WaitForLines("before-exit", "exit-stderr"),
            "exit=" + exit.ExitCode + " lines=" + string.Join("|", harness.Snapshot()));

        Assert.Equal(runId, exit.RunId);
        Assert.Equal(7, exit.ExitCode);
        Assert.False(exit.StopRequested);
        Assert.False(harness.Core.IsRunning);
    }

    private sealed class CoreHarness : IDisposable
    {
        private readonly string _directory;
        private readonly ConcurrentQueue<string> _lines = new();
        private readonly ManualResetEventSlim _exitSignal = new(false);
        private readonly object _eventGate = new();
        private CoreExitInfo? _exit;
        private int _lineCount;

        public CoreHarness(string fileName, string arguments)
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "ft-launcher-core-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            ConfigPath = Path.Combine(_directory, "sample.ftyaml");
            File.WriteAllText(ConfigPath, "listen: {}\n");

            Core = new LauncherCore(
                fileName,
                (_, configPath) =>
                {
                    ProcessStartInfo info = new()
                    {
                        FileName = fileName,
                        Arguments = arguments,
                        WorkingDirectory = Path.GetDirectoryName(configPath) ?? _directory,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = new UTF8Encoding(false),
                        StandardErrorEncoding = new UTF8Encoding(false),
                    };
                    return info;
                });
            Core.OutputReceived += (_, line) =>
            {
                _lines.Enqueue(line);
                Interlocked.Increment(ref _lineCount);
            };
            Core.ProcessExited += info =>
            {
                lock (_eventGate)
                {
                    _exit = info;
                    _exitSignal.Set();
                }
            };
        }

        public string ConfigPath { get; }

        public LauncherCore Core { get; }

        public string[] Snapshot()
        {
            return _lines.ToArray();
        }

        public bool WaitForLines(params string[] expected)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                string[] snapshot = _lines.ToArray();
                if (expected.All(item => snapshot.Any(line => line.Contains(item, StringComparison.Ordinal))))
                {
                    return true;
                }
                Thread.Sleep(20);
            }
            return false;
        }

        public CoreExitInfo WaitForExit()
        {
            Assert.True(_exitSignal.Wait(TimeSpan.FromSeconds(10)), "timed out waiting for process exit");
            lock (_eventGate)
            {
                return _exit ?? throw new InvalidOperationException("exit event was not captured");
            }
        }

        public void Dispose()
        {
            Core.Dispose();
            _exitSignal.Dispose();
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
