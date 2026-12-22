using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Serilog;
using Vanara.InteropServices;
using Vanara.PInvoke;
using static Vanara.PInvoke.FwpUClnt;
using static Vanara.PInvoke.Rpc;

namespace FortTunnel.Guard.Wfp;

internal sealed class WfpFirewall : IWfpFirewall
{
    private static readonly Guid ProviderKey = new("8f5b3a2c-6d4e-4f91-a7b8-2c3d4e5f6071");
    private static readonly Guid SublayerKey = new("d1b2c3e4-f5a6-4b7c-8d9e-0f1a2b3c4d5e");
    private static readonly TimeSpan HealthCheckInterval = TimeSpan.FromSeconds(1);
    private const ushort SublayerWeight = 0x7FFF;
    private const byte IpProtocolTcp = 6;

    private readonly object _gate = new();
    private readonly string _appIdFilePath;
    private readonly Guid _providerKey;
    private readonly Guid _sublayerKey;
    private SafeHFWPENG? _engine;
    private byte[]? _appId;
    private Timer? _healthTimer;
    private bool _sessionLost;
    private bool _disposed;

    public WfpFirewall(string appIdFilePath)
        : this(appIdFilePath, ProviderKey, SublayerKey)
    {
    }

    internal WfpFirewall(string appIdFilePath, Guid providerKey, Guid sublayerKey)
    {
        if (string.IsNullOrWhiteSpace(appIdFilePath))
        {
            throw new ArgumentException("WFP application ID path is empty", nameof(appIdFilePath));
        }
        if (providerKey == Guid.Empty)
        {
            throw new ArgumentException("WFP provider key is empty", nameof(providerKey));
        }
        if (sublayerKey == Guid.Empty)
        {
            throw new ArgumentException("WFP sublayer key is empty", nameof(sublayerKey));
        }
        if (providerKey == sublayerKey)
        {
            throw new ArgumentException("WFP provider and sublayer keys must differ");
        }
        _appIdFilePath = appIdFilePath;
        _providerKey = providerKey;
        _sublayerKey = sublayerKey;
        lock (_gate)
        {
            OpenLocked();
        }
        _healthTimer = new Timer(
            _ => ProbeSession(),
            null,
            HealthCheckInterval,
            HealthCheckInterval);
    }

    public event Action? SessionReset;

    public void AddBlock(IpPrefix prefix, Guid ruleKey, string displayName)
    {
        lock (_gate)
        {
            ThrowIfDisposedLocked();
            EnsureEngineOpenLocked();
            SafeHFWPENG engine = _engine ?? throw new InvalidOperationException("WFP session is not open");
            byte[] appId = _appId ?? throw new InvalidOperationException("WFP application ID is unavailable");

            GCHandle appIdHandle = GCHandle.Alloc(appId, GCHandleType.Pinned);
            SafeCoTaskMemStruct<FWP_V4_ADDR_AND_MASK>? v4MaskHandle = null;
            SafeCoTaskMemStruct<FWP_V6_ADDR_AND_MASK>? v6MaskHandle = null;
            IntPtr conditionsPointer = IntPtr.Zero;
            try
            {
                using SafeCoTaskMemStruct<FWP_BYTE_BLOB> appIdBlobHandle = (FWP_BYTE_BLOB?)new FWP_BYTE_BLOB
                {
                    size = (uint)appId.Length,
                    data = appIdHandle.AddrOfPinnedObject(),
                };

                FWP_CONDITION_VALUE0 remoteAddressValue;
                if (prefix.IsIPv4)
                {
                    byte[] bytes = prefix.Address.GetAddressBytes();
                    uint address = ((uint)bytes[0] << 24)
                        | ((uint)bytes[1] << 16)
                        | ((uint)bytes[2] << 8)
                        | bytes[3];
                    uint mask = prefix.PrefixLength == 0 ? 0u : 0xFFFFFFFFu << (32 - prefix.PrefixLength);
                    v4MaskHandle = (FWP_V4_ADDR_AND_MASK?)new FWP_V4_ADDR_AND_MASK
                    {
                        addr = new Ws2_32.IN_ADDR(address),
                        mask = new Ws2_32.IN_ADDR(mask),
                    };
                    remoteAddressValue = new FWP_CONDITION_VALUE0
                    {
                        type = FWP_DATA_TYPE.FWP_V4_ADDR_MASK,
                        v4AddrMask = v4MaskHandle,
                    };
                }
                else
                {
                    v6MaskHandle = (FWP_V6_ADDR_AND_MASK?)new FWP_V6_ADDR_AND_MASK
                    {
                        addr = new Ws2_32.IN6_ADDR(prefix.Address.GetAddressBytes()),
                        prefixLength = (byte)prefix.PrefixLength,
                    };
                    remoteAddressValue = new FWP_CONDITION_VALUE0
                    {
                        type = FWP_DATA_TYPE.FWP_V6_ADDR_MASK,
                        v6AddrMask = v6MaskHandle,
                    };
                }

                FWPM_FILTER_CONDITION0[] conditions =
                [
                    new FWPM_FILTER_CONDITION0
                    {
                        fieldKey = FwpUClnt.FWPM_CONDITION_ALE_APP_ID,
                        matchType = FWP_MATCH_TYPE.FWP_MATCH_EQUAL,
                        conditionValue = new FWP_CONDITION_VALUE0
                        {
                            type = FWP_DATA_TYPE.FWP_BYTE_BLOB_TYPE,
                            byteBlob = appIdBlobHandle,
                        },
                    },
                    new FWPM_FILTER_CONDITION0
                    {
                        fieldKey = FwpUClnt.FWPM_CONDITION_IP_PROTOCOL,
                        matchType = FWP_MATCH_TYPE.FWP_MATCH_EQUAL,
                        conditionValue = new FWP_CONDITION_VALUE0
                        {
                            type = FWP_DATA_TYPE.FWP_UINT8,
                            uint8 = IpProtocolTcp,
                        },
                    },
                    new FWPM_FILTER_CONDITION0
                    {
                        fieldKey = FwpUClnt.FWPM_CONDITION_IP_REMOTE_ADDRESS,
                        matchType = FWP_MATCH_TYPE.FWP_MATCH_EQUAL,
                        conditionValue = remoteAddressValue,
                    },
                ];

                int conditionSize = Marshal.SizeOf<FWPM_FILTER_CONDITION0>();
                conditionsPointer = Marshal.AllocHGlobal(conditionSize * conditions.Length);
                for (int i = 0; i < conditions.Length; i++)
                {
                    Marshal.StructureToPtr(conditions[i], IntPtr.Add(conditionsPointer, conditionSize * i), false);
                }

                Guid layerKey = prefix.IsIPv4
                    ? FwpUClnt.FWPM_LAYER_ALE_AUTH_RECV_ACCEPT_V4
                    : FwpUClnt.FWPM_LAYER_ALE_AUTH_RECV_ACCEPT_V6;
                FWPM_FILTER0 filter = new()
                {
                    filterKey = ruleKey,
                    displayData = new FWPM_DISPLAY_DATA0
                    {
                        name = displayName,
                        description = "fort-tunnel guard dynamic block",
                    },
                    layerKey = layerKey,
                    subLayerKey = _sublayerKey,
                    providerKey = new GuidPtr(_providerKey),
                    weight = new FWP_VALUE0
                    {
                        type = FWP_DATA_TYPE.FWP_EMPTY,
                    },
                    numFilterConditions = (uint)conditions.Length,
                    filterCondition = conditionsPointer,
                    action = new FWPM_ACTION0
                    {
                        type = FWP_ACTION_TYPE.FWP_ACTION_BLOCK,
                    },
                };

                Win32Error error = FwpUClnt.FwpmFilterAdd0(engine, in filter, default, out ulong _);
                ThrowIfFailed(error, "FwpmFilterAdd0");
            }
            finally
            {
                if (conditionsPointer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(conditionsPointer);
                }
                v4MaskHandle?.Dispose();
                v6MaskHandle?.Dispose();
                appIdHandle.Free();
            }
        }
    }

    public void DeleteBlock(Guid ruleKey)
    {
        lock (_gate)
        {
            ThrowIfDisposedLocked();
            SafeHFWPENG engine = _engine ?? throw new InvalidOperationException("WFP session is not open");
            Guid key = ruleKey;
            Win32Error error = FwpUClnt.FwpmFilterDeleteByKey0(engine, in key);
            ThrowIfFailed(error, "FwpmFilterDeleteByKey0");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _healthTimer?.Dispose();
            _healthTimer = null;
            CloseEngineLocked();
        }
    }

    private void ProbeSession()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_engine is not null && IsSessionHealthyLocked(_engine))
            {
                return;
            }

            bool notifyReset = !_sessionLost;
            _sessionLost = true;
            bool reopened = TryReopenLocked(out Exception? openError);
            if (reopened)
            {
                _sessionLost = false;
            }

            if (notifyReset)
            {
                Log.Warning("WFP session reset detected; clearing all active ban state");
                NotifySessionReset();
            }

            if (reopened)
            {
                Log.Information("WFP session reinitialized after reset");
            }
            else if (notifyReset)
            {
                Log.Warning(openError, "failed to reinitialize WFP session; will retry");
            }
        }
    }

    private void NotifySessionReset()
    {
        try
        {
            SessionReset?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "WFP session reset handler failed");
        }
    }

    private bool IsSessionHealthyLocked(SafeHFWPENG engine)
    {
        try
        {
            Guid key = _sublayerKey;
            Win32Error error = FwpUClnt.FwpmSubLayerGetByKey0(
                engine,
                in key,
                out SafeFwpmStruct<FWPM_SUBLAYER0> subLayer);
            using (subLayer)
            {
                return !error.Failed;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void EnsureEngineOpenLocked()
    {
        if (_engine is not null)
        {
            return;
        }

        if (!TryReopenLocked(out Exception? error))
        {
            throw new InvalidOperationException(
                "WFP session is not open: " + (error?.Message ?? "reinitialization failed"),
                error);
        }
        _sessionLost = false;
        Log.Information("WFP session reinitialized");
    }

    private bool TryReopenLocked(out Exception? error)
    {
        CloseEngineLocked();
        try
        {
            OpenLocked();
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
    }

    private void OpenLocked()
    {
        FWPM_SESSION0 session = new()
        {
            displayData = new FWPM_DISPLAY_DATA0
            {
                name = "fort-tunnel guard",
                description = "fort-tunnel guard dynamic WFP session",
            },
            flags = FWPM_SESSION_FLAG.FWPM_SESSION_FLAG_DYNAMIC,
            txnWaitTimeoutInMSec = 15000,
        };
        using SafeCoTaskMemStruct<FWPM_SESSION0> sessionHandle = (FWPM_SESSION0?)session;
        Win32Error error = FwpUClnt.FwpmEngineOpen0(
            null,
            RPC_C_AUTHN.RPC_C_AUTHN_WINNT,
            IntPtr.Zero,
            sessionHandle.DangerousGetHandle(),
            out SafeHFWPENG engine);
        ThrowIfFailed(error, "FwpmEngineOpen0");
        _engine = engine;

        try
        {
            error = FwpUClnt.FwpmGetAppIdFromFileName0(_appIdFilePath, out byte[]? appId);
            ThrowIfFailed(error, "FwpmGetAppIdFromFileName0");
            _appId = appId ?? throw new InvalidOperationException("WFP returned an empty application ID");

            FWPM_PROVIDER0 provider = new()
            {
                providerKey = _providerKey,
                displayData = new FWPM_DISPLAY_DATA0
                {
                    name = "fort-tunnel guard",
                    description = "fort-tunnel guard WFP provider",
                },
            };
            error = FwpUClnt.FwpmProviderAdd0(engine, in provider, default);
            ThrowIfFailed(error, "FwpmProviderAdd0");

            FWPM_SUBLAYER0 sublayer = new()
            {
                subLayerKey = _sublayerKey,
                displayData = new FWPM_DISPLAY_DATA0
                {
                    name = "fort-tunnel guard block",
                    description = "fort-tunnel guard dynamic block sublayer",
                },
                providerKey = new GuidPtr(_providerKey),
                weight = SublayerWeight,
            };
            error = FwpUClnt.FwpmSubLayerAdd0(engine, in sublayer, default);
            ThrowIfFailed(error, "FwpmSubLayerAdd0");
        }
        catch
        {
            CloseEngineLocked();
            throw;
        }
    }

    private void CloseEngineLocked()
    {
        SafeHFWPENG? engine = _engine;
        _engine = null;
        _appId = null;
        if (engine is not null)
        {
            engine.Dispose();
        }
    }

    private void ThrowIfDisposedLocked()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(WfpFirewall));
        }
    }

    private static void ThrowIfFailed(Win32Error error, string operation)
    {
        if (error.Failed)
        {
            int code = unchecked((int)(uint)error);
            throw new InvalidOperationException(
                operation + " failed: " + new Win32Exception(code).Message + " (error " + code + ")");
        }
    }
}
