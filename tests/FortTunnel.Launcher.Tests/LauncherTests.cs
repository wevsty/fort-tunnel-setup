using System;
using System.IO;
using FortTunnel.Launcher;
using Xunit;

namespace FortTunnel.Launcher.Tests;

public sealed class LauncherPathsTests
{
    [Fact]
    public void ValidateConfigPathReturnsFullPath()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ft-launcher-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string config = Path.Combine(directory, "sample.ftyaml");
            File.WriteAllText(config, "listen: {}\n");

            string result = LauncherPaths.ValidateConfigPath(config);

            Assert.Equal(Path.GetFullPath(config), result);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ValidateConfigPathRejectsMissingFile()
    {
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ftyaml");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => LauncherPaths.ValidateConfigPath(missing));

        Assert.Contains("cannot read the configuration file", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateConfigPathRejectsDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ft-launcher-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(
                () => LauncherPaths.ValidateConfigPath(directory));

            Assert.Contains("directory, not a file", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FindTunnelBinaryFindsSiblingExecutable()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ft-launcher-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string binary = Path.Combine(directory, "fort-tunnel.exe");
            File.WriteAllBytes(binary, []);

            string result = LauncherPaths.FindTunnelBinary(directory);

            Assert.Equal(binary, result);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FindTunnelBinaryRejectsMissingExecutable()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ft-launcher-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(
                () => LauncherPaths.FindTunnelBinary(directory));

            Assert.Contains("fort-tunnel.exe", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CheckValidatesConfigAndBinary()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ft-launcher-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string config = Path.Combine(directory, "sample.ftyaml");
            File.WriteAllText(config, "listen: {}\n");
            File.WriteAllBytes(Path.Combine(directory, "fort-tunnel.exe"), []);

            string result = LauncherPaths.Check(config, directory);

            Assert.Equal(Path.GetFullPath(config), result);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void BuildTunnelArgsUsesRunConfig()
    {
        string config = Path.Combine("C:\\Program Files\\fort-tunnel", "sample.ftyaml");

        string[] args = LauncherArguments.BuildTunnelArgs(config);

        Assert.Equal(["run", "--config", config], args);
    }
}
