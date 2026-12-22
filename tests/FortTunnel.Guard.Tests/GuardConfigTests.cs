using System;
using System.IO;
using FortTunnel.Guard;
using Xunit;

namespace FortTunnel.Guard.Tests;

public sealed class GuardConfigTests
{
    private const string SampleBlockedLine =
        "2026-12-20 21:00:00 [WARN] ip blocked: event=ip_blocked remote_ip=203.0.113.7 prefix=203.0.113.7/32 duration=30m0s reason=bad_hmac";

    [Fact]
    public void DefaultConfigMatchesCoreIpBlockedLine()
    {
        GuardConfig config = GuardConfig.CreateDefault();

        GuardMatch match = config.Match(SampleBlockedLine);

        Assert.Equal(GuardMatchKind.WfpBlock, match.Kind);
        Assert.Equal("ip_blocked", match.RuleName);
        Assert.Equal("203.0.113.7/32", match.Prefix?.ToString());
        Assert.Equal(TimeSpan.FromMinutes(30), match.Duration);
        Assert.Equal("bad_hmac", match.Reason);
    }

    [Fact]
    public void InstallerDefaultGuardConfigMatchesCoreLine()
    {
        GuardConfig config = LoadInstallerDefaultGuardConfig();

        GuardMatch match = config.Match(SampleBlockedLine);

        Assert.Equal(GuardMatchKind.WfpBlock, match.Kind);
        Assert.Equal("203.0.113.7/32", match.Prefix?.ToString());
        Assert.Equal(TimeSpan.FromMinutes(30), match.Duration);
    }

    [Fact]
    public void MissingFileUsesDefaults()
    {
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "guard.yaml");

        GuardConfig config = GuardConfig.Load(missing);

        Assert.Equal(1, config.Version);
        Assert.True(config.WfpEnabled);
        Assert.True(config.HasEnabledWfpBlockRule);
        Assert.Equal(4096, config.MaxActiveBlocks);
        Assert.Equal(Path.Combine(GuardConstants.LogsDirectory, "guard.log"), config.GuardLog.Path);
        Assert.Equal(5L * 1024 * 1024, config.GuardLog.MaxFileSizeBytes);
        Assert.Equal(1, config.GuardLog.RetainedFiles);
        Assert.Equal(Path.Combine(GuardConstants.LogsDirectory, "core.log"), config.CoreLog.Path);
        Assert.Equal(5L * 1024 * 1024, config.CoreLog.MaxFileSizeBytes);
        Assert.Equal(1, config.CoreLog.RetainedFiles);
        Assert.Equal(0, CoreSupervisor.CreateDefaultOptions(config).LogRetainedFiles);
    }

    [Fact]
    public void WfpCanBeExplicitlyDisabled()
    {
        string path = WriteConfig(
            """
            version: 1
            wfp:
              enabled: false
            """);
        try
        {
            GuardConfig config = GuardConfig.Load(path);

            Assert.False(config.WfpEnabled);
            Assert.False(config.HasEnabledWfpBlockRule);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void InstallerDefaultGuardConfigDefinesLogDefaults()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "guard.yaml");

        GuardConfig config = GuardConfig.Load(path);

        Assert.True(config.WfpEnabled);
        Assert.True(config.HasEnabledWfpBlockRule);
        Assert.EndsWith(Path.Combine("logs", "guard.log"), config.GuardLog.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(5L * 1024 * 1024, config.GuardLog.MaxFileSizeBytes);
        Assert.Equal(1, config.GuardLog.RetainedFiles);
        Assert.EndsWith(Path.Combine("logs", "core.log"), config.CoreLog.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(5L * 1024 * 1024, config.CoreLog.MaxFileSizeBytes);
        Assert.Equal(1, config.CoreLog.RetainedFiles);
    }

    [Fact]
    public void CustomLogPathsAndRotationAreLoadedRelativeToGuardConfig()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ft-guard-logs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "guard.yaml");
        File.WriteAllText(
            path,
            """
            version: 1
            logs:
              guard:
                path: "custom/guard.log"
                max_file_size_mb: 7
                retained_files: 5
              core:
                path: "core/logs/core.log"
                max_file_size_mb: 12
                retained_files: 2
            """);
        try
        {
            GuardConfig config = GuardConfig.Load(path);

            Assert.Equal(Path.Combine(directory, "custom", "guard.log"), config.GuardLog.Path);
            Assert.Equal(7L * 1024 * 1024, config.GuardLog.MaxFileSizeBytes);
            Assert.Equal(5, config.GuardLog.RetainedFiles);
            Assert.Equal(Path.Combine(directory, "core", "logs", "core.log"), config.CoreLog.Path);
            Assert.Equal(12L * 1024 * 1024, config.CoreLog.MaxFileSizeBytes);
            Assert.Equal(2, config.CoreLog.RetainedFiles);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CoreSupervisorOptionsUseConfiguredCoreLogSettings()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ft-guard-core-opts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "guard.yaml");
        File.WriteAllText(
            path,
            """
            version: 1
            logs:
              core:
                path: "my-core.log"
                max_file_size_mb: 6
                retained_files: 4
            """);
        try
        {
            GuardConfig config = GuardConfig.Load(path);
            CoreSupervisorOptions options = CoreSupervisor.CreateDefaultOptions(config);

            Assert.Equal(Path.Combine(directory, "my-core.log"), options.LogPath);
            Assert.Equal(6L * 1024 * 1024, options.LogSizeLimitBytes);
            Assert.Equal(3, options.LogRetainedFiles);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CustomRulePatternActionAndDurationAreLoaded()
    {
        string path = WriteConfig(
            """
            version: 1
            rules:
              - name: custom
                enabled: true
                pattern: '^BLOCK (?<prefix>\S+) for (?<duration>\S+)$'
                action: log-only
                duration: "5m"
            wfp:
              max_active_blocks: 12
              allowlist:
                - "198.51.100.0/24"
            """);
        try
        {
            GuardConfig config = GuardConfig.Load(path);
            Assert.Single(config.Rules);
            Assert.Equal(12, config.MaxActiveBlocks);
            Assert.Single(config.Allowlist);
            Assert.False(config.HasEnabledWfpBlockRule);

            GuardMatch match = config.Match("BLOCK 203.0.113.5/32 for 30m");
            Assert.Equal(GuardMatchKind.LogOnly, match.Kind);
            Assert.Equal("203.0.113.5/32", match.Prefix?.ToString());
            Assert.Equal(TimeSpan.FromMinutes(5), match.Duration);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RemoteIpOnlyPatternUsesFullPrefix()
    {
        string path = WriteConfig(
            """
            version: 1
            rules:
              - name: fallback
                pattern: '^BLOCK (?<remote_ip>\S+)$'
                action: wfp-block
                duration: "1m"
            """);
        try
        {
            GuardConfig config = GuardConfig.Load(path);
            GuardMatch match = config.Match("BLOCK 2001:db8::1");

            Assert.Equal(GuardMatchKind.WfpBlock, match.Kind);
            Assert.Equal("2001:db8::1/128", match.Prefix?.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("version: 2\n")]
    [InlineData("version: 1\nrules:\n  - name: bad\n    pattern: '('\n")]
    [InlineData("version: 1\nrules:\n  - name: nogroup\n    pattern: '^nothing$'\n")]
    [InlineData("version: 1\nrules:\n  - name: badaction\n    pattern: '(?<prefix>\\S+)'\n    action: explode\n")]
    [InlineData("version: 1\nrules:\n  - name: badduration\n    pattern: '(?<prefix>\\S+)'\n    duration: nope\n")]
    [InlineData("version: 1\nlogs:\n  guard:\n    path: \"\"\n")]
    [InlineData("version: 1\nlogs:\n  guard:\n    max_file_size_mb: 0\n")]
    [InlineData("version: 1\nlogs:\n  core:\n    retained_files: 0\n")]
    [InlineData("version: 1\nlogs:\n  guard:\n    path: same.log\n  core:\n    path: SAME.log\n")]
    public void InvalidConfigFailsToLoad(string yaml)
    {
        string path = WriteConfig(yaml);
        try
        {
            Assert.Throws<InvalidOperationException>(() => GuardConfig.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void InvalidPrefixCaptureReturnsInvalidMatch()
    {
        string path = WriteConfig(
            """
            version: 1
            rules:
              - name: badprefix
                pattern: '^BLOCK (?<prefix>\S+)$'
                action: wfp-block
                duration: "1m"
            """);
        try
        {
            GuardConfig config = GuardConfig.Load(path);
            GuardMatch match = config.Match("BLOCK not-an-ip");
            Assert.Equal(GuardMatchKind.Invalid, match.Kind);
            Assert.NotNull(match.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("10.0.0.0/8")]
    [InlineData("100.64.0.0/10")]
    [InlineData("127.0.0.0/8")]
    [InlineData("169.254.0.0/16")]
    [InlineData("172.16.0.0/12")]
    [InlineData("192.168.0.0/16")]
    [InlineData("::1/128")]
    [InlineData("fc00::/7")]
    [InlineData("fe80::/10")]
    public void DefaultAllowlistIncludesPrivateRanges(string prefixText)
    {
        Assert.True(IpPrefix.TryParse(prefixText, out IpPrefix expected));

        GuardConfig builtIn = GuardConfig.CreateDefault();
        Assert.Contains(expected, builtIn.Allowlist);

        GuardConfig installer = LoadInstallerDefaultGuardConfig();
        Assert.Contains(expected, installer.Allowlist);
    }

    [Theory]
    [InlineData("30m0s", 1800)]
    [InlineData("1h0m0s", 3600)]
    [InlineData("500ms", 0.5)]
    [InlineData("1h30m", 5400)]
    public void ParsesGoStyleDurations(string text, double expectedSeconds)
    {
        Assert.True(CoreDurationParser.TryParse(text, out TimeSpan duration));
        Assert.Equal(expectedSeconds, duration.TotalSeconds, precision: 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1s")]
    [InlineData("0s")]
    [InlineData("30")]
    [InlineData("31d")]
    public void RejectsInvalidDurations(string text)
    {
        Assert.False(CoreDurationParser.TryParse(text, out _));
    }

    [Fact]
    public void PrefixOverlapAndSpecialUseAreDetected()
    {
        Assert.True(IpPrefix.TryParse("192.0.2.0/24", out IpPrefix network));
        Assert.True(IpPrefix.TryParse("192.0.2.10/32", out IpPrefix host));
        Assert.True(IpPrefix.TryParse("198.51.100.0/24", out IpPrefix other));
        Assert.True(network.Overlaps(host));
        Assert.False(network.Overlaps(other));
        Assert.True(network.IsBlockable());

        Assert.True(IpPrefix.TryParse("127.0.0.1/32", out IpPrefix loopback));
        Assert.False(loopback.IsBlockable());
        Assert.True(IpPrefix.TryParse("2001:db8::/64", out IpPrefix v6));
        Assert.Equal("2001:db8::/64", v6.ToString());
    }

    private static GuardConfig LoadInstallerDefaultGuardConfig()
    {
        string scriptPath = Path.Combine(AppContext.BaseDirectory, "init_config.ps1");
        string script = File.ReadAllText(scriptPath);
        const string startMarker = "$GuardConfigTemplate = @'";
        int start = script.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, "guard configuration template was not found in init_config.ps1");
        start = script.IndexOf('\n', start);
        Assert.True(start >= 0, "guard configuration template start line was not terminated");
        start++;
        int end = script.IndexOf("\n'@", start, StringComparison.Ordinal);
        Assert.True(end >= 0, "guard configuration template terminator was not found in init_config.ps1");
        string yaml = script.Substring(start, end - start).TrimEnd('\r');
        string path = WriteConfig(yaml);
        try
        {
            return GuardConfig.Load(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteConfig(string yaml)
    {
        string path = Path.Combine(Path.GetTempPath(), "ft-guard-config-" + Guid.NewGuid().ToString("N") + ".yaml");
        File.WriteAllText(path, yaml);
        return path;
    }
}
