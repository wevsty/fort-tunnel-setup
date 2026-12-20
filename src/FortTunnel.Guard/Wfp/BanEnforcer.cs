using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Serilog;

namespace FortTunnel.Guard.Wfp;

internal sealed class BanEnforcer : IAsyncDisposable
{
    private enum CommandKind
    {
        Line,
        Expire,
        Clear,
        Reset,
    }

    private readonly record struct BanCommand(CommandKind Kind, string? Text, IpPrefix? Prefix, Guid RuleId);

    private sealed class BanEntry
    {
        public BanEntry(IpPrefix prefix, Guid ruleId, DateTime expiresAt, string? reason, Timer timer)
        {
            Prefix = prefix;
            RuleId = ruleId;
            ExpiresAt = expiresAt;
            Reason = reason;
            Timer = timer;
        }

        public IpPrefix Prefix { get; }

        public Guid RuleId { get; }

        public DateTime ExpiresAt { get; set; }

        public string? Reason { get; set; }

        public Timer Timer { get; set; }
    }

    private readonly object _gate = new();
    private readonly GuardConfig _config;
    private readonly IWfpFirewall? _firewall;
    private readonly Channel<BanCommand> _channel;
    private readonly Dictionary<IpPrefix, BanEntry> _active = new();
    private readonly Task _workerTask;
    private Task? _stopTask;
    private long _droppedLines;
    private DateTime _lastDroppedLogUtc = DateTime.MinValue;
    private DateTime _lastErrorLogUtc = DateTime.MinValue;

    public BanEnforcer(GuardConfig config, IWfpFirewall? firewall)
    {
        _config = config;
        _firewall = firewall;
        _channel = Channel.CreateBounded<BanCommand>(new BoundedChannelOptions(1024)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        if (_firewall is not null)
        {
            _firewall.SessionReset += OnFirewallSessionReset;
        }
        _workerTask = Task.Run(WorkerAsync);
    }

    public void EnqueueLine(string line)
    {
        if (!_channel.Writer.TryWrite(new BanCommand(CommandKind.Line, line, null, Guid.Empty)))
        {
            Interlocked.Increment(ref _droppedLines);
            LogRateLimited(ref _lastDroppedLogUtc, "guard event queue is full; dropping core log line for WFP matching");
        }
    }

    public void NotifyCoreExited(int exitCode)
    {
        _channel.Writer.TryWrite(new BanCommand(
            CommandKind.Clear,
            "core exited with code " + exitCode,
            null,
            Guid.Empty));
    }

    public Task StopAsync()
    {
        lock (_gate)
        {
            _stopTask ??= StopAsyncCore();
            return _stopTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private async Task StopAsyncCore()
    {
        _channel.Writer.TryWrite(new BanCommand(CommandKind.Clear, "guard service stopping", null, Guid.Empty));
        _channel.Writer.TryComplete();

        try
        {
            await _workerTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            Log.Warning("timed out waiting for WFP enforcement worker to stop");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "WFP enforcement worker failed while stopping");
        }

        foreach (BanEntry entry in _active.Values)
        {
            entry.Timer.Dispose();
        }
        _active.Clear();
        if (_firewall is not null)
        {
            _firewall.SessionReset -= OnFirewallSessionReset;
            _firewall.Dispose();
        }
    }

    private void OnFirewallSessionReset()
    {
        _channel.Writer.TryWrite(new BanCommand(
            CommandKind.Reset,
            "WFP session reset",
            null,
            Guid.Empty));
    }

    private async Task WorkerAsync()
    {
        try
        {
            await foreach (BanCommand command in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                switch (command.Kind)
                {
                    case CommandKind.Line:
                        ProcessLine(command.Text ?? string.Empty);
                        break;
                    case CommandKind.Expire:
                        ProcessExpire(command.Prefix!.Value, command.RuleId);
                        break;
                    case CommandKind.Clear:
                        ClearActive(command.Text ?? "clear");
                        break;
                    case CommandKind.Reset:
                        ResetActive(command.Text ?? "WFP session reset");
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "WFP enforcement worker stopped unexpectedly");
        }
    }

    private void ProcessLine(string line)
    {
        GuardMatch match = _config.Match(line);
        switch (match.Kind)
        {
            case GuardMatchKind.NoMatch:
            case GuardMatchKind.Ignored:
                return;
            case GuardMatchKind.Invalid:
                LogRateLimited(
                    ref _lastErrorLogUtc,
                    "guard rule {Rule} could not parse core log line: {Error}",
                    match.RuleName ?? "?",
                    match.Error ?? "unknown error");
                return;
            case GuardMatchKind.LogOnly:
            case GuardMatchKind.WfpBlock:
                break;
            default:
                return;
        }

        if (match.Prefix is not { } prefix || match.Duration is not { } duration)
        {
            return;
        }

        if (match.Kind == GuardMatchKind.WfpBlock && !_config.WfpEnabled)
        {
            LogRateLimited(
                ref _lastErrorLogUtc,
                "WFP blocking is disabled by configuration; ignoring block for {Prefix} (rule {Rule})",
                prefix,
                match.RuleName ?? "?");
            return;
        }

        if (!prefix.IsBlockable())
        {
            LogRateLimited(
                ref _lastErrorLogUtc,
                "refusing to block special-use address {Prefix} (rule {Rule})",
                prefix,
                match.RuleName ?? "?");
            return;
        }

        if (IsAllowlisted(prefix))
        {
            Log.Information(
                "allowlist skipped WFP block for {Prefix} (rule {Rule})",
                prefix,
                match.RuleName ?? "?");
            return;
        }

        if (match.Kind == GuardMatchKind.LogOnly)
        {
            Log.Information(
                "log-only rule {Rule}: would block {Prefix} for {Duration} (reason={Reason})",
                match.RuleName ?? "?",
                prefix,
                duration,
                match.Reason ?? string.Empty);
            return;
        }

        ApplyBlock(prefix, duration, match.Reason, match.RuleName ?? "?");
    }

    private bool IsAllowlisted(IpPrefix prefix)
    {
        foreach (IpPrefix allowed in _config.Allowlist)
        {
            if (allowed.Overlaps(prefix))
            {
                return true;
            }
        }
        return false;
    }

    private void ApplyBlock(IpPrefix prefix, TimeSpan duration, string? reason, string ruleName)
    {
        if (_firewall is null)
        {
            LogRateLimited(
                ref _lastErrorLogUtc,
                "WFP is unavailable; cannot add block rule for {Prefix}",
                prefix);
            return;
        }

        DateTime expiresAt;
        try
        {
            expiresAt = DateTime.UtcNow.Add(duration);
        }
        catch (ArgumentOutOfRangeException)
        {
            LogRateLimited(
                ref _lastErrorLogUtc,
                "block duration {Duration} is out of range for {Prefix}",
                duration,
                prefix);
            return;
        }

        if (_active.TryGetValue(prefix, out BanEntry? existing))
        {
            if (expiresAt <= existing.ExpiresAt)
            {
                return;
            }
            existing.Timer.Dispose();
            existing.ExpiresAt = expiresAt;
            existing.Reason = reason;
            existing.Timer = ScheduleExpiry(prefix, existing.RuleId, duration);
            Log.Information(
                "extended WFP block for {Prefix} to {ExpiresAt:O} (rule {Rule} reason={Reason})",
                prefix,
                existing.ExpiresAt,
                ruleName,
                reason ?? string.Empty);
            return;
        }

        if (_active.Count >= _config.MaxActiveBlocks)
        {
            LogRateLimited(
                ref _lastErrorLogUtc,
                "WFP active block limit {Limit} reached; skipping {Prefix}",
                _config.MaxActiveBlocks,
                prefix);
            return;
        }

        Guid ruleId = Guid.NewGuid();
        try
        {
            _firewall.AddBlock(prefix, ruleId, "fort-tunnel guard block " + prefix);
        }
        catch (Exception ex)
        {
            LogRateLimited(
                ref _lastErrorLogUtc,
                ex,
                "failed to add WFP block for {Prefix}: {Message}",
                prefix,
                ex.Message);
            return;
        }

        Timer timer = ScheduleExpiry(prefix, ruleId, duration);
        _active.Add(prefix, new BanEntry(prefix, ruleId, expiresAt, reason, timer));
        Log.Information(
            "blocked {Prefix} with WFP for {Duration} (rule {Rule} reason={Reason})",
            prefix,
            duration,
            ruleName,
            reason ?? string.Empty);
    }

    private Timer ScheduleExpiry(IpPrefix prefix, Guid ruleId, TimeSpan duration)
    {
        return new Timer(
            _ => _channel.Writer.TryWrite(new BanCommand(CommandKind.Expire, null, prefix, ruleId)),
            null,
            duration,
            Timeout.InfiniteTimeSpan);
    }

    private void ProcessExpire(IpPrefix prefix, Guid ruleId)
    {
        if (!_active.TryGetValue(prefix, out BanEntry? entry) || entry.RuleId != ruleId)
        {
            return;
        }

        _active.Remove(prefix);
        entry.Timer.Dispose();
        if (_firewall is not null)
        {
            try
            {
                _firewall.DeleteBlock(ruleId);
            }
            catch (Exception ex)
            {
                LogRateLimited(
                    ref _lastErrorLogUtc,
                    ex,
                    "failed to remove WFP block for {Prefix}: {Message}",
                    prefix,
                    ex.Message);
            }
        }
        Log.Information("unblocked {Prefix} (expired)", prefix);
    }

    private void ClearActive(string reason)
    {
        if (_active.Count == 0)
        {
            return;
        }

        int count = _active.Count;
        foreach (BanEntry entry in _active.Values)
        {
            entry.Timer.Dispose();
            if (_firewall is not null)
            {
                try
                {
                    _firewall.DeleteBlock(entry.RuleId);
                }
                catch (Exception ex)
                {
                    LogRateLimited(
                        ref _lastErrorLogUtc,
                        ex,
                        "failed to remove WFP block for {Prefix}: {Message}",
                        entry.Prefix,
                        ex.Message);
                }
            }
        }
        _active.Clear();
        Log.Information("cleared {Count} WFP block rule(s): {Reason}", count, reason);
    }

    private void ResetActive(string reason)
    {
        int count = _active.Count;
        foreach (BanEntry entry in _active.Values)
        {
            entry.Timer.Dispose();
        }
        _active.Clear();
        Log.Information("reset WFP ban state ({Count} active block(s) cleared): {Reason}", count, reason);
    }

    private static void LogRateLimited(ref DateTime lastLogUtc, string template, params object?[] args)
    {
        DateTime now = DateTime.UtcNow;
        if (now - lastLogUtc < TimeSpan.FromSeconds(1))
        {
            return;
        }
        lastLogUtc = now;
        Log.Warning(template, args);
    }

    private static void LogRateLimited(
        ref DateTime lastLogUtc,
        Exception exception,
        string template,
        params object?[] args)
    {
        DateTime now = DateTime.UtcNow;
        if (now - lastLogUtc < TimeSpan.FromSeconds(1))
        {
            return;
        }
        lastLogUtc = now;
        Log.Error(exception, template, args);
    }
}
