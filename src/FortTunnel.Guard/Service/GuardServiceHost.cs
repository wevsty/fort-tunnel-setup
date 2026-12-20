using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace FortTunnel.Guard.Service;

internal static class GuardServiceHost
{
    public static async Task<int> RunAsync()
    {
        string configPath = GuardConstants.GuardConfigPath;
        bool configExists = File.Exists(configPath);
        GuardConfig config;
        Exception? configError = null;
        try
        {
            config = GuardConfig.Load(configPath);
        }
        catch (Exception ex)
        {
            config = GuardConfig.CreateDefault();
            configError = ex;
        }

        GuardLog.Configure(config.GuardLog);
        try
        {
            if (configError is not null)
            {
                Log.Error(configError, "failed to load guard configuration from {Path}", configPath);
                return 1;
            }
            if (configExists)
            {
                Log.Information("loading guard configuration from {Path}", configPath);
            }
            else
            {
                Log.Warning(
                    "guard configuration not found at {Path}; using built-in defaults",
                    configPath);
            }

            HostApplicationBuilder builder = Host.CreateApplicationBuilder(Array.Empty<string>());
            builder.Logging.ClearProviders();
            builder.Services.Configure<HostOptions>(options =>
            {
                options.ShutdownTimeout = TimeSpan.FromSeconds(15);
            });
            builder.Services.AddWindowsService(options =>
            {
                options.ServiceName = GuardConstants.ServiceName;
            });
            builder.Services.AddSingleton(config);
            builder.Services.AddHostedService<GuardWorker>();

            using IHost host = builder.Build();
            await host.RunAsync().ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "fort-tunnel guard service host failed");
            return 1;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }
}
