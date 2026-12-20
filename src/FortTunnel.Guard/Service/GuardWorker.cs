using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FortTunnel.Guard.Wfp;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace FortTunnel.Guard.Service;

internal sealed class GuardWorker : BackgroundService
{
    private readonly Func<GuardConfig, ICoreSupervisor> _supervisorFactory;
    private readonly Func<GuardConfig, IWfpFirewall?> _firewallFactory;
    private readonly GuardConfig _config;

    public GuardWorker(GuardConfig config)
        : this(config, config => CoreSupervisor.CreateDefault(config), CreateFirewall)
    {
    }

    internal GuardWorker(
        GuardConfig config,
        Func<GuardConfig, ICoreSupervisor>? supervisorFactory = null,
        Func<GuardConfig, IWfpFirewall?>? firewallFactory = null)
    {
        _config = config;
        _supervisorFactory = supervisorFactory ?? (cfg => CoreSupervisor.CreateDefault(cfg));
        _firewallFactory = firewallFactory ?? (_ => null);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Log.Information("fort-tunnel guard service started");

        GuardConfig config = _config;
        IWfpFirewall? firewall = null;
        if (!config.WfpEnabled)
        {
            Log.Information("WFP blocking is disabled by configuration");
        }
        else if (config.HasEnabledWfpBlockRule)
        {
            try
            {
                firewall = _firewallFactory(config);
                Log.Information("WFP enforcement initialized");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "failed to initialize WFP; continuing without WFP enforcement");
                firewall = null;
            }
        }

        await using BanEnforcer enforcer = new(config, firewall);
        ICoreSupervisor supervisor = _supervisorFactory(config);
        supervisor.OutputLine += enforcer.EnqueueLine;
        supervisor.CoreExited += enforcer.NotifyCoreExited;

        try
        {
            await supervisor.StartAsync(stoppingToken).ConfigureAwait(false);

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }

            Log.Information("fort-tunnel guard service stopping");
            await supervisor.StopAsync().ConfigureAwait(false);
            await enforcer.StopAsync().ConfigureAwait(false);
            Log.Information("fort-tunnel guard service stopped");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            Log.Error(ex, "fort-tunnel guard service failed");
            try
            {
                await supervisor.StopAsync().ConfigureAwait(false);
            }
            catch (Exception stopEx)
            {
                Log.Error(stopEx, "failed to stop core supervisor after error");
            }
            try
            {
                await enforcer.StopAsync().ConfigureAwait(false);
            }
            catch (Exception stopEx)
            {
                Log.Error(stopEx, "failed to stop WFP enforcement after error");
            }
            throw;
        }
        catch (OperationCanceledException)
        {
            try
            {
                await supervisor.StopAsync().ConfigureAwait(false);
            }
            catch (Exception stopEx)
            {
                Log.Error(stopEx, "failed to stop core supervisor after cancellation");
            }
            try
            {
                await enforcer.StopAsync().ConfigureAwait(false);
            }
            catch (Exception stopEx)
            {
                Log.Error(stopEx, "failed to stop WFP enforcement after cancellation");
            }
            Log.Information("fort-tunnel guard service stopped");
        }
        finally
        {
            supervisor.OutputLine -= enforcer.EnqueueLine;
            supervisor.CoreExited -= enforcer.NotifyCoreExited;
        }
    }

    private static IWfpFirewall CreateFirewall(GuardConfig config)
    {
        _ = config;
        return new WfpFirewall(GuardConstants.CoreExecutablePath);
    }
}
