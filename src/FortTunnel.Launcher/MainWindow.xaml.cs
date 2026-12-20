using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FortTunnel.Launcher;

public partial class MainWindow : Window
{
    private const int MaxLogCharacters = 2_000_000;
    private const int MaxLinesPerTick = 2_000;

    private string? _configPath;
    private readonly LauncherCore _core = new();
    private readonly ConcurrentQueue<LogEntry> _pendingLog = new();
    private readonly DispatcherTimer _logTimer;
    private int _activeRunId;
    private bool _closed;

    public MainWindow()
        : this(null)
    {
    }

    public MainWindow(string? configPath)
    {
        InitializeComponent();
        _configPath = configPath;
        UpdateConfigPathText();
        SetState(configPath is null ? "No configuration selected" : "Stopped", running: false);

        _core.OutputReceived += OnCoreOutput;
        _core.ProcessExited += OnCoreExited;

        _logTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _logTimer.Tick += (_, _) => DrainLogQueue();

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _logTimer.Start();
        if (_configPath is not null)
        {
            StartCore();
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _closed = true;
        _logTimer.Stop();
        _core.OutputReceived -= OnCoreOutput;
        _core.ProcessExited -= OnCoreExited;
        _core.Dispose();
    }

    private void OpenMenuItem_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = "Open fort-tunnel configuration",
            Filter = "fort-tunnel configuration (*.ftyaml)|*.ftyaml|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (_configPath is not null)
        {
            string? directory = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                dialog.InitialDirectory = directory;
            }
        }

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        string configPath;
        try
        {
            configPath = LauncherPaths.Check(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                ex.Message,
                "fort-tunnel launcher",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        if (_core.IsRunning)
        {
            MessageBoxResult answer = MessageBox.Show(
                this,
                "The current configuration is running. Stop it and open the selected configuration?",
                "fort-tunnel launcher",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes || !StopCore())
            {
                return;
            }
        }

        _configPath = configPath;
        UpdateConfigPathText();
        StartCore();
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void StartMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_configPath is not null && !_core.IsRunning)
        {
            StartCore();
        }
    }

    private void StopMenuItem_Click(object sender, RoutedEventArgs e)
    {
        StopCore();
    }

    private void RestartMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (StopCore())
        {
            StartCore();
        }
    }

    private void StartCore()
    {
        if (_core.IsRunning || _configPath is null)
        {
            return;
        }

        ClearLog();
        SetState("Starting...", running: true);
        try
        {
            int runId = _core.Start(_configPath);
            _activeRunId = runId;
            SetState("Running", running: true);
        }
        catch (Exception ex)
        {
            _activeRunId = 0;
            SetState("Failed to start", running: false);
            MessageBox.Show(
                this,
                ex.Message,
                "fort-tunnel launcher",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private bool StopCore()
    {
        try
        {
            bool stopped = _core.Stop();
            if (stopped)
            {
                DrainLogQueue();
                _activeRunId = 0;
                SetState("Stopped", running: false);
            }
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                ex.Message,
                "fort-tunnel launcher",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    private void ClearLog()
    {
        _pendingLog.Clear();
        LogBox.Clear();
    }

    private void UpdateConfigPathText()
    {
        string display = _configPath ?? "(none)";
        ConfigPathText.Text = "Configuration: " + display;
        ConfigPathText.ToolTip = _configPath;
    }

    private void SetState(string state, bool running)
    {
        StateText.Text = state;
        bool hasConfig = _configPath is not null;
        StartMenuItem.IsEnabled = hasConfig && !running;
        StopMenuItem.IsEnabled = hasConfig && running;
        RestartMenuItem.IsEnabled = hasConfig && running;
    }

    private void OnCoreOutput(int runId, string line)
    {
        if (_closed)
        {
            return;
        }
        _pendingLog.Enqueue(new LogEntry(runId, line));
    }

    private void OnCoreExited(CoreExitInfo info)
    {
        if (_closed)
        {
            return;
        }
        Dispatcher.BeginInvoke(
            new Action(() => HandleCoreExited(info)),
            DispatcherPriority.Background);
    }

    private void HandleCoreExited(CoreExitInfo info)
    {
        if (_closed || info.RunId != _activeRunId)
        {
            return;
        }

        DrainLogQueue();
        _activeRunId = 0;
        SetState(
            info.StopRequested ? "Stopped" : "Exited (code " + info.ExitCode + ")",
            running: false);
    }

    private void DrainLogQueue()
    {
        if (_pendingLog.IsEmpty)
        {
            return;
        }

        StringBuilder builder = new();
        int appended = 0;
        while (appended < MaxLinesPerTick && _pendingLog.TryDequeue(out LogEntry entry))
        {
            if (entry.RunId != _activeRunId)
            {
                continue;
            }
            builder.Append(entry.Line);
            builder.Append(Environment.NewLine);
            appended++;
        }

        if (builder.Length == 0)
        {
            return;
        }

        LogBox.AppendText(builder.ToString());
        if (LogBox.Text.Length > MaxLogCharacters)
        {
            string current = LogBox.Text;
            int start = current.Length - MaxLogCharacters;
            int nextLine = current.IndexOf('\n', start);
            if (nextLine >= 0 && nextLine + 1 < current.Length)
            {
                start = nextLine + 1;
            }
            LogBox.Text = current[start..];
        }
        LogBox.ScrollToEnd();
    }

    private readonly struct LogEntry
    {
        public LogEntry(int runId, string line)
        {
            RunId = runId;
            Line = line;
        }

        public int RunId { get; }

        public string Line { get; }
    }
}
