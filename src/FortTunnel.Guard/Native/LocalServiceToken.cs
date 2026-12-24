using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FortTunnel.Guard.Native;

/// <summary>
/// Creates a restricted primary token for the built-in LocalService account.
/// The guard service runs as LocalSystem and uses this token to launch the
/// network-facing core process with minimal privileges.
/// </summary>
internal sealed class LocalServiceToken : IDisposable
{
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const uint Logon32LogonService = 5;
    private const uint Logon32ProviderDefault = 0;
    private const uint DisableMaxPrivilege = 0x00000001;
    private const uint SeGroupIntegrity = 0x00000020;
    private const int TokenIntegrityLevelClass = 25;
    private const string LowIntegritySid = "S-1-16-4096";

    private IntPtr _handle;

    private LocalServiceToken(IntPtr handle)
    {
        _handle = handle;
    }

    public IntPtr Handle
    {
        get
        {
            if (_handle == IntPtr.Zero)
            {
                throw new ObjectDisposedException(nameof(LocalServiceToken));
            }
            return _handle;
        }
    }

    public static LocalServiceToken Create()
    {
        EnableCallerPrivileges();

        if (!LogonUserW(
                "LocalService",
                "NT AUTHORITY",
                null,
                Logon32LogonService,
                Logon32ProviderDefault,
                out IntPtr serviceToken))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "failed to log on LocalService account");
        }

        try
        {
            if (!CreateRestrictedToken(
                    serviceToken,
                    DisableMaxPrivilege,
                    0,
                    IntPtr.Zero,
                    0,
                    IntPtr.Zero,
                    0,
                    IntPtr.Zero,
                    out IntPtr restrictedToken))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "failed to create restricted LocalService token");
            }
            if (restrictedToken == IntPtr.Zero)
            {
                throw new InvalidOperationException("failed to create restricted LocalService token");
            }
            try
            {
                SetIntegrityLevel(restrictedToken, LowIntegritySid);
            }
            catch
            {
                CloseHandle(restrictedToken);
                throw;
            }
            return new LocalServiceToken(restrictedToken);
        }
        finally
        {
            CloseHandle(serviceToken);
        }
    }

    private static void SetIntegrityLevel(IntPtr token, string sidString)
    {
        if (!ConvertStringSidToSidW(sidString, out IntPtr sid))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "failed to create integrity level SID");
        }
        try
        {
            TOKEN_MANDATORY_LABEL label = new()
            {
                Label = new SID_AND_ATTRIBUTES
                {
                    Sid = sid,
                    Attributes = SeGroupIntegrity,
                },
            };
            uint size = (uint)(Marshal.SizeOf<TOKEN_MANDATORY_LABEL>() + GetLengthSid(sid));
            if (!SetTokenInformation(token, TokenIntegrityLevelClass, ref label, size))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "failed to set LocalService token integrity level");
            }
        }
        finally
        {
            LocalFree(sid);
        }
    }

    public void Dispose()
    {
        IntPtr handle = _handle;
        _handle = IntPtr.Zero;
        if (handle != IntPtr.Zero)
        {
            CloseHandle(handle);
        }
    }

    private static void EnableCallerPrivileges()
    {
        if (!OpenProcessToken(
                GetCurrentProcess(),
                TokenAdjustPrivileges | TokenQuery,
                out IntPtr token))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "failed to open guard process token");
        }
        try
        {
            EnablePrivilege(token, "SeTcbPrivilege");
            EnablePrivilege(token, "SeAssignPrimaryTokenPrivilege");
            EnablePrivilege(token, "SeIncreaseQuotaPrivilege");
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private static void EnablePrivilege(IntPtr token, string name)
    {
        if (!LookupPrivilegeValueW(null, name, out LUID luid))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "failed to look up privilege " + name);
        }

        TOKEN_PRIVILEGES privileges = new()
        {
            PrivilegeCount = 1,
            Luid = luid,
            Attributes = SePrivilegeEnabled,
        };
        Marshal.SetLastPInvokeError(0);
        if (!AdjustTokenPrivileges(
                token,
                false,
                ref privileges,
                0,
                IntPtr.Zero,
                IntPtr.Zero))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "failed to enable privilege " + name);
        }

        int error = Marshal.GetLastWin32Error();
        if (error != 0)
        {
            throw new Win32Exception(error, "failed to enable privilege " + name);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SID_AND_ATTRIBUTES
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_MANDATORY_LABEL
    {
        public SID_AND_ATTRIBUTES Label;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(
        IntPtr processHandle,
        uint desiredAccess,
        out IntPtr tokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValueW(
        string? lpSystemName,
        string lpName,
        out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr tokenHandle,
        [MarshalAs(UnmanagedType.Bool)] bool disableAllPrivileges,
        ref TOKEN_PRIVILEGES newState,
        uint bufferLength,
        IntPtr previousState,
        IntPtr returnLength);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LogonUserW(
        string lpszUsername,
        string? lpszDomain,
        string? lpszPassword,
        uint dwLogonType,
        uint dwLogonProvider,
        out IntPtr phToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateRestrictedToken(
        IntPtr existingTokenHandle,
        uint flags,
        uint disableSidCount,
        IntPtr sidsToDisable,
        uint deletePrivilegeCount,
        IntPtr privilegesToDelete,
        uint restrictedSidCount,
        IntPtr sidsToRestrict,
        out IntPtr newTokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSidToSidW(
        string stringSid,
        out IntPtr sid);

    [DllImport("advapi32.dll")]
    private static extern uint GetLengthSid(IntPtr sid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        ref TOKEN_MANDATORY_LABEL tokenInformation,
        uint tokenInformationLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
