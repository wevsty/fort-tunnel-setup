using System;
using System.IO;
using Serilog;

namespace FortTunnel.Guard;

internal static class GuardLog
{
    public static void Configure(LogFileOptions options)
    {
        try
        {
            string? directory = Path.GetDirectoryName(options.Path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.File(
                    options.Path,
                    fileSizeLimitBytes: options.MaxFileSizeBytes,
                    rollOnFileSizeLimit: true,
                    retainedFileCountLimit: options.RetainedFiles,
                    outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
                .CreateLogger();
        }
        catch (Exception ex)
        {
            Log.Logger = new LoggerConfiguration().CreateLogger();
            Console.Error.WriteLine("failed to initialize guard log: " + ex.Message);
        }
    }
}
