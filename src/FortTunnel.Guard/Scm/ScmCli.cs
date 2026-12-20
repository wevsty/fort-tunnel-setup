using System;
using System.Text.Json;

namespace FortTunnel.Guard.Scm;

internal static class ScmCli
{
    public static int Install()
    {
        ScmManager.Install();
        Console.WriteLine("Service installed: " + GuardConstants.ServiceName);
        return 0;
    }

    public static int Uninstall()
    {
        ScmManager.Uninstall();
        Console.WriteLine("Service removed: " + GuardConstants.ServiceName);
        return 0;
    }

    public static int Start()
    {
        ScmManager.Start();
        Console.WriteLine("Service started: " + GuardConstants.ServiceName);
        return 0;
    }

    public static int Stop()
    {
        ScmManager.Stop();
        Console.WriteLine("Service stopped: " + GuardConstants.ServiceName);
        return 0;
    }

    public static int Restart()
    {
        ScmManager.Restart();
        Console.WriteLine("Service restarted: " + GuardConstants.ServiceName);
        return 0;
    }

    public static int Status(string[] args)
    {
        bool json = false;
        if (args.Length > 1 || (args.Length == 1 && args[0] != "--json"))
        {
            throw new ArgumentException("usage: fort-tunnel-guard.exe status [--json]");
        }
        if (args.Length == 1)
        {
            json = true;
        }

        ServiceStatusInfo status = ScmManager.GetStatus();
        if (json)
        {
            string payload = JsonSerializer.Serialize(new
            {
                name = GuardConstants.ServiceName,
                installed = status.Installed,
                state = status.State,
            });
            Console.WriteLine(payload);
        }
        else
        {
            Console.WriteLine(status.State);
        }
        return 0;
    }
}
