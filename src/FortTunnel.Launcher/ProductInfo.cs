using System;
using System.Reflection;

namespace FortTunnel.Launcher;

internal static class ProductInfo
{
    public const string Name = "fort-tunnel launcher";

    public static string Version
    {
        get
        {
            Version? version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null ? "dev" : version.ToString(3);
        }
    }
}
