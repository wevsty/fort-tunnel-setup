using System;
using System.IO;
using System.Security;

namespace FortTunnel.Launcher;

internal static class LauncherPaths
{
    public const string TunnelBinaryName = "fort-tunnel.exe";

    public static string ValidateConfigPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("the configuration path is empty");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            throw new InvalidOperationException("cannot resolve the configuration path: " + ex.Message, ex);
        }

        if (Directory.Exists(fullPath))
        {
            throw new InvalidOperationException("the configuration path is a directory, not a file: " + fullPath);
        }

        if (!File.Exists(fullPath))
        {
            throw new InvalidOperationException("cannot read the configuration file: " + fullPath);
        }

        return fullPath;
    }

    public static string FindTunnelBinary(string launcherDirectory)
    {
        string binary = Path.Combine(launcherDirectory, TunnelBinaryName);
        if (!File.Exists(binary))
        {
            throw new InvalidOperationException(
                "cannot find " + binary + " (it must be in the same directory as ftyaml-launcher.exe)");
        }
        return binary;
    }

    public static string LauncherDirectory()
    {
        string? processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath))
        {
            throw new InvalidOperationException("cannot locate the launcher executable");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(processPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            throw new InvalidOperationException("cannot locate the launcher executable: " + ex.Message, ex);
        }

        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory))
        {
            throw new InvalidOperationException("cannot locate the launcher directory");
        }
        return directory;
    }

    public static string Check(string path, string? launcherDirectory = null)
    {
        string configPath = ValidateConfigPath(path);
        FindTunnelBinary(launcherDirectory ?? LauncherDirectory());
        return configPath;
    }
}
