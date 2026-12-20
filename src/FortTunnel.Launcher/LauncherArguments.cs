namespace FortTunnel.Launcher;

internal static class LauncherArguments
{
    public static string[] BuildTunnelArgs(string configPath)
    {
        return ["run", "--config", configPath];
    }
}
