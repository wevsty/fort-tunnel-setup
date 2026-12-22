using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FortTunnel.Guard;
using FortTunnel.Guard.Wfp;
using Xunit;

namespace FortTunnel.Guard.Tests;

public sealed class BanEnforcerTests
{
    [Fact]
    public async Task BlockingEventAddsRuleAndExpiresIt()
    {
        FakeFirewall firewall = new();
        GuardConfig config = Config(
            """
            version: 1
            rules:
              - name: ip_blocked
                pattern: '^ANY (?<prefix>\S+) (?<duration>\S+)$'
                action: wfp-block
                duration: "150ms"
            """);
        await using BanEnforcer enforcer = new(config, firewall);

        enforcer.EnqueueLine("ANY 203.0.113.7/32 150ms");
        Assert.True(await WaitUntilAsync(() => firewall.Added.Count == 1));
        Assert.Equal("203.0.113.7/32", firewall.Added.First().Prefix.ToString());

        Assert.True(await WaitUntilAsync(() => firewall.Deleted.Count == 1));
        Assert.Equal(firewall.Added.First().RuleId, firewall.Deleted.First());

        await enforcer.StopAsync();
        Assert.True(firewall.Disposed);
    }

    [Fact]
    public async Task LogOnlyAndIgnoreDoNotTouchWfp()
    {
        FakeFirewall firewall = new();
        GuardConfig config = Config(
            """
            version: 1
            rules:
              - name: log_only
                pattern: '^LOG (?<prefix>\S+) (?<duration>\S+)$'
                action: log-only
                duration: "1m"
              - name: ignored
                pattern: '^IGNORE (?<prefix>\S+) (?<duration>\S+)$'
                action: ignore
                duration: "1m"
            """);
        await using BanEnforcer enforcer = new(config, firewall);

        enforcer.EnqueueLine("LOG 203.0.113.8/32 30s");
        enforcer.EnqueueLine("IGNORE 203.0.113.9/32 30s");
        await Task.Delay(200);

        Assert.Empty(firewall.Added);
        await enforcer.StopAsync();
    }

    [Fact]
    public async Task DisabledWfpDoesNotTouchFirewall()
    {
        FakeFirewall firewall = new();
        GuardConfig config = Config(
            """
            version: 1
            rules:
              - name: rule
                pattern: '^BLOCK (?<prefix>\S+) (?<duration>\S+)$'
                action: wfp-block
                duration: "1m"
            wfp:
              enabled: false
            """);
        await using BanEnforcer enforcer = new(config, firewall);

        enforcer.EnqueueLine("BLOCK 203.0.113.12/32 30s");
        await Task.Delay(200);

        Assert.Empty(firewall.Added);
        await enforcer.StopAsync();
    }

    [Fact]
    public async Task AllowlistSpecialUseAndMaxRulesAreRespected()
    {
        FakeFirewall firewall = new();
        GuardConfig config = Config(
            """
            version: 1
            rules:
              - name: rule
                pattern: '^BLOCK (?<prefix>\S+) (?<duration>\S+)$'
                action: wfp-block
                duration: "1m"
            wfp:
              max_active_blocks: 1
              allowlist:
                - "198.51.100.0/24"
            """);
        await using BanEnforcer enforcer = new(config, firewall);

        enforcer.EnqueueLine("BLOCK 127.0.0.1/32 30s");
        enforcer.EnqueueLine("BLOCK 198.51.100.5/32 30s");
        enforcer.EnqueueLine("BLOCK 203.0.113.10/32 30s");
        Assert.True(await WaitUntilAsync(() => firewall.Added.Count == 1));
        enforcer.EnqueueLine("BLOCK 203.0.113.11/32 30s");
        await Task.Delay(200);

        Assert.Single(firewall.Added);
        Assert.Equal("203.0.113.10/32", firewall.Added.First().Prefix.ToString());
        await enforcer.StopAsync();
    }

    [Fact]
    public async Task FirewallSessionResetClearsStateWithoutDeletingOldRules()
    {
        FakeFirewall firewall = new();
        GuardConfig config = Config(
            """
            version: 1
            rules:
              - name: rule
                pattern: '^BLOCK (?<prefix>\S+) (?<duration>\S+)$'
                action: wfp-block
                duration: "10m"
            wfp:
              max_active_blocks: 1
            """);
        await using BanEnforcer enforcer = new(config, firewall);

        enforcer.EnqueueLine("BLOCK 203.0.113.30/32 10m");
        Assert.True(await WaitUntilAsync(() => firewall.Added.Count == 1));

        firewall.RaiseSessionReset();
        enforcer.EnqueueLine("BLOCK 203.0.113.31/32 10m");
        Assert.True(await WaitUntilAsync(() => firewall.Added.Count == 2));

        Assert.Equal("203.0.113.30/32", firewall.Added.First().Prefix.ToString());
        Assert.Equal("203.0.113.31/32", firewall.Added.Last().Prefix.ToString());
        Assert.Empty(firewall.Deleted);
        await enforcer.StopAsync();
    }

    [Fact]
    public async Task CoreExitClearsActiveRules()
    {
        FakeFirewall firewall = new();
        GuardConfig config = Config(
            """
            version: 1
            rules:
              - name: rule
                pattern: '^BLOCK (?<prefix>\S+) (?<duration>\S+)$'
                action: wfp-block
                duration: "10m"
            """);
        await using BanEnforcer enforcer = new(config, firewall);

        enforcer.EnqueueLine("BLOCK 203.0.113.20/32 30s");
        Assert.True(await WaitUntilAsync(() => firewall.Added.Count == 1));

        enforcer.NotifyCoreExited(7);
        Assert.True(await WaitUntilAsync(() => firewall.Deleted.Count == 1));
        Assert.Equal(firewall.Added.First().RuleId, firewall.Deleted.First());
    }

    private static GuardConfig Config(string yaml)
    {
        string path = Path.Combine(Path.GetTempPath(), "ft-ban-test-" + Guid.NewGuid().ToString("N") + ".yaml");
        File.WriteAllText(path, yaml);
        try
        {
            return GuardConfig.Load(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }
            await Task.Delay(25);
        }
        return false;
    }

    private sealed class FakeFirewall : IWfpFirewall
    {
        private readonly object _gate = new();

        public ConcurrentQueue<(IpPrefix Prefix, Guid RuleId)> Added { get; } = new();

        public ConcurrentQueue<Guid> Deleted { get; } = new();

        public event Action? SessionReset;

        public bool Disposed { get; private set; }

        public void RaiseSessionReset()
        {
            SessionReset?.Invoke();
        }

        public void AddBlock(IpPrefix prefix, Guid ruleKey, string displayName)
        {
            Added.Enqueue((prefix, ruleKey));
        }

        public void DeleteBlock(Guid ruleKey)
        {
            Deleted.Enqueue(ruleKey);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                Disposed = true;
            }
        }
    }
}

public sealed class WfpFirewallTests
{
    private static readonly Guid TestProviderKey = new("9a3d6f2c-41b8-4e7a-b5c9-2d8f0a6e1c74");
    private static readonly Guid TestSublayerKey = new("c4e8a1d5-7b2f-4c93-8e6a-1f0b3d9c5e28");

    [Fact]
    public void CanAddAndDeleteIpv4AndIpv6Filters()
    {
        string appPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("process path is unavailable");
        using WfpFirewall firewall = new(appPath, TestProviderKey, TestSublayerKey);

        Guid v4Rule = Guid.NewGuid();
        firewall.AddBlock(Parse("192.0.2.10/32"), v4Rule, "fort-tunnel guard test v4");
        firewall.DeleteBlock(v4Rule);

        Guid v6Rule = Guid.NewGuid();
        firewall.AddBlock(Parse("2001:db8::/64"), v6Rule, "fort-tunnel guard test v6");
        firewall.DeleteBlock(v6Rule);
    }

    private static IpPrefix Parse(string value)
    {
        Assert.True(IpPrefix.TryParse(value, out IpPrefix prefix));
        return prefix;
    }
}
