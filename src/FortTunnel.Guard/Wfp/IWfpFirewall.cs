using System;

namespace FortTunnel.Guard.Wfp;

internal interface IWfpFirewall : IDisposable
{
    event Action? SessionReset;

    void AddBlock(IpPrefix prefix, Guid ruleKey, string displayName);

    void DeleteBlock(Guid ruleKey);
}
