using System;
using System.Threading.Tasks;
using FortTunnel.Guard.Scm;
using FortTunnel.Guard.Service;

namespace FortTunnel.Guard;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 2;
        }

        string command = args[0];
        if (command == "--service")
        {
            return await GuardServiceHost.RunAsync().ConfigureAwait(false);
        }
        if (command is "--help" or "-h")
        {
            PrintUsage();
            return 0;
        }
        if (command == "--version")
        {
            Console.WriteLine("fort-tunnel guard " + GuardConstants.Version);
            return 0;
        }

        string[] remaining = args[1..];
        try
        {
            switch (command.ToLowerInvariant())
            {
                case "install":
                    EnsureNoArguments(command, remaining);
                    return ScmCli.Install();
                case "uninstall":
                    EnsureNoArguments(command, remaining);
                    return ScmCli.Uninstall();
                case "start":
                    EnsureNoArguments(command, remaining);
                    return ScmCli.Start();
                case "stop":
                    EnsureNoArguments(command, remaining);
                    return ScmCli.Stop();
                case "restart":
                    EnsureNoArguments(command, remaining);
                    return ScmCli.Restart();
                case "status":
                    return ScmCli.Status(remaining);
                default:
                    Console.Error.WriteLine("error: unknown command '" + command + "'");
                    PrintUsage();
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 1;
        }
    }

    private static void EnsureNoArguments(string command, string[] remaining)
    {
        if (remaining.Length != 0)
        {
            throw new ArgumentException("command '" + command + "' does not accept arguments");
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("fort-tunnel guard");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  fort-tunnel-guard.exe --service");
        Console.WriteLine("  fort-tunnel-guard.exe install");
        Console.WriteLine("  fort-tunnel-guard.exe uninstall");
        Console.WriteLine("  fort-tunnel-guard.exe start");
        Console.WriteLine("  fort-tunnel-guard.exe stop");
        Console.WriteLine("  fort-tunnel-guard.exe restart");
        Console.WriteLine("  fort-tunnel-guard.exe status [--json]");
        Console.WriteLine("  fort-tunnel-guard.exe --version");
    }
}
