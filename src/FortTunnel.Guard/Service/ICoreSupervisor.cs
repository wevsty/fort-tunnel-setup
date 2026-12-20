using System;
using System.Threading;
using System.Threading.Tasks;

namespace FortTunnel.Guard.Service;

internal interface ICoreSupervisor
{
    event Action<string>? OutputLine;

    event Action<int>? CoreExited;

    Task StartAsync(CancellationToken stoppingToken);

    Task StopAsync();
}
