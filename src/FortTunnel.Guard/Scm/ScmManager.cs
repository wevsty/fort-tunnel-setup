using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;

namespace FortTunnel.Guard.Scm;

internal sealed record ServiceStatusInfo(bool Installed, string State);

internal static class ScmManager
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ScManagerCreateService = 0x0002;
    private const uint ScManagerAllAccess = 0xF003F;

    private const uint ServiceWin32OwnProcess = 0x00000010;
    private const uint ServiceAutoStart = 0x00000002;
    private const uint ServiceErrorNormal = 0x00000001;
    private const uint ServiceAllAccess = 0xF01FF;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceDelete = 0x00010000;

    private const int ErrorAccessDenied = 5;
    private const int ErrorServiceExists = 1073;
    private const int ErrorServiceDoesNotExist = 1060;
    private const int ErrorServiceMarkedForDelete = 1072;

    private const uint ServiceConfigDescription = 1;
    private const uint ServiceConfigFailureActions = 2;
    private const uint ServiceConfigDelayedAutoStartInfo = 3;
    private const uint ServiceConfigFailureActionsFlag = 4;

    private const uint ScActionRestart = 1;
    private const uint FailureResetPeriodSeconds = 3600;
    private const uint FailureRestartDelayMilliseconds = 10000;

    private const int ServiceControllerTimeoutMilliseconds = 30000;
    private const int UninstallTimeoutMilliseconds = 15000;

    public static void Install()
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new InvalidOperationException("cannot locate the guard executable");
        }
        string binaryPath = "\"" + System.IO.Path.GetFullPath(exePath) + "\" --service";

        IntPtr scm = OpenScManager(ScManagerAllAccess, "install");
        IntPtr service = IntPtr.Zero;
        try
        {
            service = CreateServiceW(
                scm,
                GuardConstants.ServiceName,
                GuardConstants.ServiceDisplayName,
                ServiceAllAccess,
                ServiceWin32OwnProcess,
                ServiceAutoStart,
                ServiceErrorNormal,
                binaryPath,
                null,
                IntPtr.Zero,
                null,
                null,
                null);
            if (service == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == ErrorServiceExists)
                {
                    throw new InvalidOperationException(
                        "service '" + GuardConstants.ServiceName + "' already exists; remove the existing service before installing");
                }
                throw new InvalidOperationException(
                    "failed to create service '" + GuardConstants.ServiceName + "': " + Win32Message(error));
            }

            ConfigureService(service);
        }
        finally
        {
            if (service != IntPtr.Zero)
            {
                CloseServiceHandle(service);
            }
            if (scm != IntPtr.Zero)
            {
                CloseServiceHandle(scm);
            }
        }
    }

    public static void Uninstall()
    {
        if (TryGetServiceStatus(out ServiceStatusInfo? status, out Exception? queryError))
        {
            if (status is { Installed: true })
            {
                StopInternal();
            }
        }
        else if (queryError is not null && !IsServiceMissing(queryError))
        {
            throw new InvalidOperationException("failed to query service status: " + queryError.Message, queryError);
        }

        IntPtr scm = OpenScManager(ScManagerConnect, "uninstall");
        try
        {
            IntPtr service = OpenServiceW(
                scm,
                GuardConstants.ServiceName,
                ServiceDelete | ServiceQueryStatus | ServiceStop);
            if (service == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == ErrorServiceDoesNotExist)
                {
                    return;
                }
                throw new InvalidOperationException(
                    "failed to open service for removal: " + Win32Message(error));
            }

            try
            {
                if (!DeleteService(service))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != ErrorServiceDoesNotExist && error != ErrorServiceMarkedForDelete)
                    {
                        throw new InvalidOperationException("failed to delete service: " + Win32Message(error));
                    }
                }
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }

        WaitForServiceRemoval();
    }

    public static void Start()
    {
        using ServiceController controller = new(GuardConstants.ServiceName);
        try
        {
            ServiceControllerStatus state = GetStatus(controller);
            if (state == ServiceControllerStatus.Running)
            {
                return;
            }
            if (state == ServiceControllerStatus.StartPending)
            {
                WaitForState(controller, ServiceControllerStatus.Running, stopOnStopped: true);
                return;
            }
            if (state == ServiceControllerStatus.StopPending)
            {
                WaitForState(controller, ServiceControllerStatus.Stopped, stopOnStopped: false);
            }

            controller.Start();
            WaitForState(controller, ServiceControllerStatus.Running, stopOnStopped: true);
        }
        catch (InvalidOperationException ex) when (IsServiceMissing(ex))
        {
            throw new InvalidOperationException(
                "service '" + GuardConstants.ServiceName + "' is not installed", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException("failed to start service: " + ex.Message, ex);
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException("failed to start service: " + ex.Message, ex);
        }
    }

    public static void Stop()
    {
        StopInternal();
    }

    public static void Restart()
    {
        Stop();
        Start();
    }

    public static ServiceStatusInfo GetStatus()
    {
        if (TryGetServiceStatus(out ServiceStatusInfo? status, out Exception? error))
        {
            return status!;
        }
        throw new InvalidOperationException("failed to query service status: " + error!.Message, error);
    }

    private static void StopInternal()
    {
        using ServiceController controller = new(GuardConstants.ServiceName);
        try
        {
            ServiceControllerStatus state = controller.Status;
            if (state == ServiceControllerStatus.Stopped)
            {
                return;
            }
            if (state == ServiceControllerStatus.StopPending)
            {
                WaitForState(controller, ServiceControllerStatus.Stopped, stopOnStopped: false);
                return;
            }
            if (state == ServiceControllerStatus.StartPending)
            {
                WaitForState(controller, ServiceControllerStatus.Running, stopOnStopped: true);
            }

            controller.Stop();
            WaitForState(controller, ServiceControllerStatus.Stopped, stopOnStopped: false);
        }
        catch (InvalidOperationException ex) when (IsServiceMissing(ex))
        {
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException("failed to stop service: " + ex.Message, ex);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorServiceDoesNotExist)
        {
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException("failed to stop service: " + ex.Message, ex);
        }
    }

    private static bool TryGetServiceStatus(out ServiceStatusInfo? status, out Exception? error)
    {
        status = null;
        error = null;
        try
        {
            using ServiceController controller = new(GuardConstants.ServiceName);
            ServiceControllerStatus state = controller.Status;
            status = new ServiceStatusInfo(true, state.ToString());
            return true;
        }
        catch (InvalidOperationException ex) when (IsServiceMissing(ex))
        {
            status = new ServiceStatusInfo(false, "NonExistent");
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            error = ex;
            return false;
        }
    }

    private static ServiceControllerStatus GetStatus(ServiceController controller)
    {
        try
        {
            return controller.Status;
        }
        catch (InvalidOperationException ex) when (IsServiceMissing(ex))
        {
            throw;
        }
    }

    private static void WaitForState(
        ServiceController controller,
        ServiceControllerStatus target,
        bool stopOnStopped)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(ServiceControllerTimeoutMilliseconds);
        while (true)
        {
            controller.Refresh();
            ServiceControllerStatus state = controller.Status;
            if (state == target)
            {
                return;
            }
            if (stopOnStopped && state == ServiceControllerStatus.Stopped)
            {
                throw new InvalidOperationException(
                    "service stopped before reaching state " + target);
            }
            if (DateTime.UtcNow >= deadline)
            {
                throw new InvalidOperationException(
                    "timed out waiting for service state " + target + " (current: " + state + ")");
            }
            Thread.Sleep(200);
        }
    }

    private static bool IsServiceMissing(Exception ex)
    {
        Exception? current = ex;
        while (current is not null)
        {
            if (current is Win32Exception win32 && win32.NativeErrorCode == ErrorServiceDoesNotExist)
            {
                return true;
            }
            current = current.InnerException;
        }
        return false;
    }

    private static IntPtr OpenScManager(uint access, string operation)
    {
        IntPtr scm = OpenSCManagerW(null, null, access);
        if (scm == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            if (error == ErrorAccessDenied)
            {
                throw new InvalidOperationException(
                    "administrator privileges are required to " + operation + " the service");
            }
            throw new InvalidOperationException(
                "failed to open the Service Control Manager: " + Win32Message(error));
        }
        return scm;
    }

    private static void ConfigureService(IntPtr service)
    {
        SERVICE_DESCRIPTION description = new()
        {
            lpDescription = GuardConstants.ServiceDescription,
        };
        if (!ChangeServiceConfig2Description(service, ServiceConfigDescription, ref description))
        {
            throw new InvalidOperationException(
                "failed to set service description: " + Win32Message(Marshal.GetLastWin32Error()));
        }

        SERVICE_DELAYED_AUTO_START_INFO delayed = new()
        {
            fDelayedAutostart = true,
        };
        if (!ChangeServiceConfig2DelayedAutoStart(service, ServiceConfigDelayedAutoStartInfo, ref delayed))
        {
            throw new InvalidOperationException(
                "failed to configure delayed auto start: " + Win32Message(Marshal.GetLastWin32Error()));
        }

        SC_ACTION[] actionValues =
        [
            new SC_ACTION { Type = ScActionRestart, Delay = FailureRestartDelayMilliseconds },
            new SC_ACTION { Type = ScActionRestart, Delay = FailureRestartDelayMilliseconds },
            new SC_ACTION { Type = ScActionRestart, Delay = FailureRestartDelayMilliseconds },
        ];
        int actionSize = Marshal.SizeOf<SC_ACTION>();
        IntPtr actions = Marshal.AllocHGlobal(actionSize * actionValues.Length);
        try
        {
            for (int i = 0; i < actionValues.Length; i++)
            {
                Marshal.StructureToPtr(actionValues[i], IntPtr.Add(actions, actionSize * i), false);
            }

            SERVICE_FAILURE_ACTIONS failureActions = new()
            {
                dwResetPeriod = FailureResetPeriodSeconds,
                lpRebootMsg = null,
                lpCommand = null,
                cActions = (uint)actionValues.Length,
                lpsaActions = actions,
            };
            if (!ChangeServiceConfig2FailureActions(service, ServiceConfigFailureActions, ref failureActions))
            {
                throw new InvalidOperationException(
                    "failed to configure service recovery actions: " + Win32Message(Marshal.GetLastWin32Error()));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(actions);
        }

        SERVICE_FAILURE_ACTIONS_FLAG failureFlag = new()
        {
            fFailureActionsOnNonCrashFailures = true,
        };
        if (!ChangeServiceConfig2FailureActionsFlag(service, ServiceConfigFailureActionsFlag, ref failureFlag))
        {
            throw new InvalidOperationException(
                "failed to configure service recovery flag: " + Win32Message(Marshal.GetLastWin32Error()));
        }
    }

    private static void WaitForServiceRemoval()
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(UninstallTimeoutMilliseconds);
        while (true)
        {
            if (TryGetServiceStatus(out ServiceStatusInfo? status, out Exception? error)
                && status is { Installed: false })
            {
                return;
            }
            if (error is not null && IsServiceMissing(error))
            {
                return;
            }
            if (DateTime.UtcNow >= deadline)
            {
                throw new InvalidOperationException(
                    "service deletion is still pending; stop the process using the service and try again");
            }
            Thread.Sleep(200);
        }
    }

    private static string Win32Message(int error)
    {
        return new Win32Exception(error).Message + " (error " + error + ")";
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr scManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateServiceW(
        IntPtr scManager,
        string serviceName,
        string displayName,
        uint desiredAccess,
        uint serviceType,
        uint startType,
        uint errorControl,
        string binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2Description(
        IntPtr service,
        uint infoLevel,
        ref SERVICE_DESCRIPTION info);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2DelayedAutoStart(
        IntPtr service,
        uint infoLevel,
        ref SERVICE_DELAYED_AUTO_START_INFO info);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2FailureActions(
        IntPtr service,
        uint infoLevel,
        ref SERVICE_FAILURE_ACTIONS info);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2FailureActionsFlag(
        IntPtr service,
        uint infoLevel,
        ref SERVICE_FAILURE_ACTIONS_FLAG info);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteService(IntPtr service);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_DESCRIPTION
    {
        public string? lpDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_DELAYED_AUTO_START_INFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fDelayedAutostart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SC_ACTION
    {
        public uint Type;
        public uint Delay;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_FAILURE_ACTIONS
    {
        public uint dwResetPeriod;
        public string? lpRebootMsg;
        public string? lpCommand;
        public uint cActions;
        public IntPtr lpsaActions;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_FAILURE_ACTIONS_FLAG
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fFailureActionsOnNonCrashFailures;
    }
}
