using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using YamlDotNet.Serialization;

namespace FortTunnel.Guard;

internal enum GuardAction
{
    WfpBlock,
    LogOnly,
    Ignore,
}

internal enum GuardMatchKind
{
    NoMatch,
    Ignored,
    LogOnly,
    WfpBlock,
    Invalid,
}

internal sealed record GuardMatch(
    GuardMatchKind Kind,
    string? RuleName,
    IpPrefix? Prefix,
    TimeSpan? Duration,
    string? Reason,
    string? Error);

internal sealed class GuardRule
{
    public GuardRule(
        string name,
        bool enabled,
        string patternText,
        Regex pattern,
        GuardAction action,
        TimeSpan? fixedDuration)
    {
        Name = name;
        Enabled = enabled;
        PatternText = patternText;
        Pattern = pattern;
        Action = action;
        FixedDuration = fixedDuration;
    }

    public string Name { get; }

    public bool Enabled { get; }

    public string PatternText { get; }

    public Regex Pattern { get; }

    public GuardAction Action { get; }

    public TimeSpan? FixedDuration { get; }
}

internal sealed class GuardConfig
{
    public const string DefaultIpBlockedPattern =
        @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} \[WARN\] ip blocked: event=ip_blocked remote_ip=(?<remote_ip>\S+) prefix=(?<prefix>\S+) duration=(?<duration>\S+) reason=(?<reason>\S+)\s*$";

    private GuardConfig(
        int version,
        IReadOnlyList<GuardRule> rules,
        bool wfpEnabled,
        int maxActiveBlocks,
        IReadOnlyList<IpPrefix> allowlist,
        LogFileOptions guardLog,
        LogFileOptions coreLog)
    {
        Version = version;
        Rules = rules;
        WfpEnabled = wfpEnabled;
        MaxActiveBlocks = maxActiveBlocks;
        Allowlist = allowlist;
        GuardLog = guardLog;
        CoreLog = coreLog;
    }

    public int Version { get; }

    public IReadOnlyList<GuardRule> Rules { get; }

    public bool WfpEnabled { get; }

    public int MaxActiveBlocks { get; }

    public IReadOnlyList<IpPrefix> Allowlist { get; }

    public LogFileOptions GuardLog { get; }

    public LogFileOptions CoreLog { get; }

    public bool HasEnabledWfpBlockRule =>
        WfpEnabled && Rules.Any(rule => rule.Enabled && rule.Action == GuardAction.WfpBlock);

    public static GuardConfig Load(string path)
    {
        if (!File.Exists(path))
        {
            return CreateDefault();
        }

        string yaml;
        try
        {
            yaml = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("failed to read guard configuration " + path + ": " + ex.Message, ex);
        }

        GuardConfigFile? file;
        try
        {
            IDeserializer deserializer = new DeserializerBuilder()
                .IgnoreUnmatchedProperties()
                .Build();
            file = deserializer.Deserialize<GuardConfigFile>(yaml);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("failed to parse guard configuration " + path + ": " + ex.Message, ex);
        }

        if (file is null)
        {
            throw new InvalidOperationException("guard configuration is empty: " + path);
        }

        string configDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? GuardConstants.BaseDirectory;
        return Build(file, path, configDirectory);
    }

    public static GuardConfig CreateDefault()
    {
        return Build(
            new GuardConfigFile(),
            "<built-in defaults>",
            Path.Combine(GuardConstants.BaseDirectory, "services"));
    }

    internal static List<string> CreateDefaultAllowlist()
    {
        return
        [
            "10.0.0.0/8",
            "100.64.0.0/10",
            "127.0.0.0/8",
            "169.254.0.0/16",
            "172.16.0.0/12",
            "192.168.0.0/16",
            "::1/128",
            "fc00::/7",
            "fe80::/10",
        ];
    }

    public GuardMatch Match(string line)
    {
        foreach (GuardRule rule in Rules)
        {
            if (!rule.Enabled)
            {
                continue;
            }

            Match match;
            try
            {
                match = rule.Pattern.Match(line);
            }
            catch (RegexMatchTimeoutException)
            {
                return new GuardMatch(
                    GuardMatchKind.Invalid,
                    rule.Name,
                    null,
                    null,
                    null,
                    "regex timed out");
            }

            if (!match.Success)
            {
                continue;
            }

            if (rule.Action == GuardAction.Ignore)
            {
                return new GuardMatch(GuardMatchKind.Ignored, rule.Name, null, null, null, null);
            }

            string? prefixText = GetGroup(match, "prefix");
            string? remoteIpText = GetGroup(match, "remote_ip");
            if (prefixText is null && remoteIpText is null)
            {
                return Invalid(rule, "pattern did not capture prefix or remote_ip");
            }

            IpPrefix prefix;
            if (prefixText is not null)
            {
                if (!IpPrefix.TryParse(prefixText, out prefix))
                {
                    return Invalid(rule, "invalid prefix value '" + prefixText + "'");
                }
            }
            else if (!IpPrefix.TryParse(remoteIpText, out prefix))
            {
                return Invalid(rule, "invalid remote_ip value '" + remoteIpText + "'");
            }

            TimeSpan duration;
            if (rule.FixedDuration is { } fixedDuration)
            {
                duration = fixedDuration;
            }
            else
            {
                string? durationText = GetGroup(match, "duration");
                if (!CoreDurationParser.TryParse(durationText, out duration))
                {
                    return Invalid(rule, "missing or invalid duration value '" + (durationText ?? string.Empty) + "'");
                }
            }

            string? reason = GetGroup(match, "reason");
            GuardMatchKind kind = rule.Action == GuardAction.LogOnly
                ? GuardMatchKind.LogOnly
                : GuardMatchKind.WfpBlock;
            return new GuardMatch(kind, rule.Name, prefix, duration, reason, null);
        }

        return new GuardMatch(GuardMatchKind.NoMatch, null, null, null, null, null);
    }

    private static GuardMatch Invalid(GuardRule rule, string error)
    {
        return new GuardMatch(GuardMatchKind.Invalid, rule.Name, null, null, null, error);
    }

    private static string? GetGroup(Match match, string name)
    {
        Group group = match.Groups[name];
        if (!group.Success)
        {
            return null;
        }
        string value = group.Value.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1].Trim();
        }
        return value.Length == 0 ? null : value;
    }

    private static GuardConfig Build(GuardConfigFile file, string source, string configDirectory)
    {
        if (file.Version != 1)
        {
            throw new InvalidOperationException(
                "unsupported guard configuration version " + file.Version + " in " + source);
        }
        if (file.Rules is null)
        {
            throw new InvalidOperationException("guard configuration rules must be a list: " + source);
        }

        List<GuardRule> rules = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (GuardRuleFile ruleFile in file.Rules)
        {
            string name = (ruleFile.Name ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                throw new InvalidOperationException("guard rule name must not be empty: " + source);
            }
            if (!names.Add(name))
            {
                throw new InvalidOperationException("duplicate guard rule name '" + name + "' in " + source);
            }

            string patternText = ruleFile.Pattern ?? string.Empty;
            if (patternText.Trim().Length == 0)
            {
                throw new InvalidOperationException("guard rule '" + name + "' has an empty pattern");
            }

            Regex pattern;
            try
            {
                pattern = new Regex(
                    patternText,
                    RegexOptions.Compiled | RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(250));
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException(
                    "guard rule '" + name + "' has an invalid regex: " + ex.Message,
                    ex);
            }

            string[] groupNames = pattern.GetGroupNames();
            if (!groupNames.Contains("prefix", StringComparer.Ordinal)
                && !groupNames.Contains("remote_ip", StringComparer.Ordinal))
            {
                throw new InvalidOperationException(
                    "guard rule '" + name + "' regex must define a named group 'prefix' or 'remote_ip'");
            }

            GuardAction action = ParseAction(ruleFile.Action, name);
            TimeSpan? fixedDuration = ParseDuration(ruleFile.Duration, name);
            rules.Add(new GuardRule(
                name,
                ruleFile.Enabled,
                patternText,
                pattern,
                action,
                fixedDuration));
        }

        WfpConfigFile wfp = file.Wfp ?? new WfpConfigFile();
        if (wfp.MaxActiveBlocks <= 0)
        {
            throw new InvalidOperationException(
                "wfp.max_active_blocks must be a positive integer in " + source);
        }

        List<IpPrefix> allowlist = [];
        if (wfp.Allowlist is not null)
        {
            foreach (string item in wfp.Allowlist)
            {
                if (!IpPrefix.TryParse(item, out IpPrefix prefix))
                {
                    throw new InvalidOperationException(
                        "invalid wfp.allowlist entry '" + item + "' in " + source);
                }
                if (!allowlist.Contains(prefix))
                {
                    allowlist.Add(prefix);
                }
            }
        }

        LogsConfigFile logsFile = file.Logs ?? new LogsConfigFile();
        LogFileOptions guardLog = BuildLogOptions(
            logsFile.Guard,
            "logs.guard",
            "guard.log",
            defaultMaxFileSizeMb: 5,
            defaultRetainedFiles: 1,
            configDirectory,
            source);
        LogFileOptions coreLog = BuildLogOptions(
            logsFile.Core,
            "logs.core",
            "core.log",
            defaultMaxFileSizeMb: 5,
            defaultRetainedFiles: 1,
            configDirectory,
            source);
        if (string.Equals(guardLog.Path, coreLog.Path, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "logs.guard.path and logs.core.path must not point to the same file in " + source);
        }

        return new GuardConfig(1, rules, wfp.Enabled, wfp.MaxActiveBlocks, allowlist, guardLog, coreLog);
    }

    private static LogFileOptions BuildLogOptions(
        LogFileConfigFile? file,
        string section,
        string defaultFileName,
        int defaultMaxFileSizeMb,
        int defaultRetainedFiles,
        string configDirectory,
        string source)
    {
        string pathText;
        if (file?.Path is null)
        {
            pathText = Path.Combine("logs", defaultFileName);
        }
        else if (string.IsNullOrWhiteSpace(file.Path))
        {
            throw new InvalidOperationException(section + ".path must not be empty in " + source);
        }
        else
        {
            pathText = file.Path.Trim();
        }

        string path;
        try
        {
            path = Path.IsPathFullyQualified(pathText)
                ? Path.GetFullPath(pathText)
                : Path.GetFullPath(Path.Combine(configDirectory, pathText));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            throw new InvalidOperationException(
                section + ".path is invalid in " + source + ": " + ex.Message,
                ex);
        }

        int maxFileSizeMb = file?.MaxFileSizeMb ?? defaultMaxFileSizeMb;
        if (maxFileSizeMb <= 0)
        {
            throw new InvalidOperationException(
                section + ".max_file_size_mb must be a positive integer in " + source);
        }

        int retainedFiles = file?.RetainedFiles ?? defaultRetainedFiles;
        if (retainedFiles <= 0)
        {
            throw new InvalidOperationException(
                section + ".retained_files must be a positive integer in " + source);
        }

        return new LogFileOptions
        {
            Path = path,
            MaxFileSizeBytes = maxFileSizeMb * 1024L * 1024L,
            RetainedFiles = retainedFiles,
        };
    }

    private static GuardAction ParseAction(string? value, string ruleName)
    {
        string action = (value ?? "wfp-block").Trim().ToLowerInvariant();
        return action switch
        {
            "wfp-block" => GuardAction.WfpBlock,
            "log-only" => GuardAction.LogOnly,
            "ignore" => GuardAction.Ignore,
            _ => throw new InvalidOperationException(
                "guard rule '" + ruleName + "' has unsupported action '" + value + "'"),
        };
    }

    private static TimeSpan? ParseDuration(string? value, string ruleName)
    {
        string duration = (value ?? "core").Trim();
        if (duration.Equals("core", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        if (!CoreDurationParser.TryParse(duration, out TimeSpan parsed))
        {
            throw new InvalidOperationException(
                "guard rule '" + ruleName + "' has invalid duration '" + value + "'");
        }
        return parsed;
    }
}

internal sealed class GuardConfigFile
{
    [YamlMember(Alias = "version")]
    public int Version { get; set; } = 1;

    [YamlMember(Alias = "rules")]
    public List<GuardRuleFile>? Rules { get; set; } =
    [
        new GuardRuleFile
        {
            Name = "ip_blocked",
            Pattern = GuardConfig.DefaultIpBlockedPattern,
        },
    ];

    [YamlMember(Alias = "wfp")]
    public WfpConfigFile? Wfp { get; set; } = new();

    [YamlMember(Alias = "logs")]
    public LogsConfigFile? Logs { get; set; } = new();
}

internal sealed class GuardRuleFile
{
    [YamlMember(Alias = "name")]
    public string? Name { get; set; } = "ip_blocked";

    [YamlMember(Alias = "enabled")]
    public bool Enabled { get; set; } = true;

    [YamlMember(Alias = "pattern")]
    public string? Pattern { get; set; } = GuardConfig.DefaultIpBlockedPattern;

    [YamlMember(Alias = "action")]
    public string? Action { get; set; } = "wfp-block";

    [YamlMember(Alias = "duration")]
    public string? Duration { get; set; } = "core";
}

internal sealed class WfpConfigFile
{
    [YamlMember(Alias = "enabled")]
    public bool Enabled { get; set; } = true;

    [YamlMember(Alias = "max_active_blocks")]
    public int MaxActiveBlocks { get; set; } = 4096;

    [YamlMember(Alias = "allowlist")]
    public List<string>? Allowlist { get; set; } = GuardConfig.CreateDefaultAllowlist();
}

internal sealed class LogsConfigFile
{
    [YamlMember(Alias = "guard")]
    public LogFileConfigFile? Guard { get; set; } = new();

    [YamlMember(Alias = "core")]
    public LogFileConfigFile? Core { get; set; } = new();
}

internal sealed class LogFileConfigFile
{
    [YamlMember(Alias = "path")]
    public string? Path { get; set; }

    [YamlMember(Alias = "max_file_size_mb")]
    public int? MaxFileSizeMb { get; set; }

    [YamlMember(Alias = "retained_files")]
    public int? RetainedFiles { get; set; }
}
