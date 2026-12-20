using System;
using System.IO;
using System.Reflection;

namespace FortTunnel.Guard;

internal static class GuardConstants
{
    public const string ServiceName = "fort-tunnel";
    public const string ServiceDisplayName = "fort-tunnel services";
    public const string ConfigRelativePath = @"services\service.yaml";
    public const string LogsRelativePath = @"services\logs";
    public const string GuardConfigFileName = "guard.yaml";
    public const string CoreLogFileName = "core.log";
    public const string GuardLogFileName = "guard.log";

    public static string BaseDirectory
    {
        get
        {
            string? processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
            {
                throw new InvalidOperationException("cannot locate the guard executable");
            }
            string? directory = Path.GetDirectoryName(Path.GetFullPath(processPath));
            if (string.IsNullOrEmpty(directory))
            {
                throw new InvalidOperationException("cannot locate the guard directory");
            }
            return directory;
        }
    }

    public static string ConfigPath => Path.Combine(BaseDirectory, "services", "service.yaml");

    public static string GuardConfigPath => Path.Combine(BaseDirectory, "services", GuardConfigFileName);

    public static string CoreExecutablePath => Path.Combine(BaseDirectory, "fort-tunnel.exe");

    public static string LogsDirectory => Path.Combine(BaseDirectory, "services", "logs");

    public static string GuardLogPath => Path.Combine(LogsDirectory, GuardLogFileName);

    public static string ServiceDescription => "fort-tunnel services for " + ConfigPath;

    public static string Version
    {
        get
        {
            Version? version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null ? "dev" : version.ToString(3);
        }
    }
}
