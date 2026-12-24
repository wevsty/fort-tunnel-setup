using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace FortTunnel.Native;

/// <summary>
/// Owns a Job Object. Limits are opt-in and must be configured explicitly
/// through <see cref="EnableKillOnJobClose"/> and <see cref="SetActiveProcessLimit"/>.
/// </summary>
internal sealed class JobObject : IDisposable
{
    private const int JobObjectExtendedLimitInformationClass = 9;
    private const uint JobObjectLimitActiveProcess = 0x00000008;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;

    private IntPtr _handle;
    private uint _limitFlags;
    private uint _activeProcessLimit;

    public JobObject()
    {
        _handle = CreateJobObjectW(IntPtr.Zero, null);
        if (_handle == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to create job object");
        }
    }

    public void EnableKillOnJobClose()
    {
        EnsureNotDisposed();
        uint limitFlags = _limitFlags | JobObjectLimitKillOnJobClose;
        ApplyLimits(limitFlags, _activeProcessLimit);
        _limitFlags = limitFlags;
    }

    public void SetActiveProcessLimit(uint limit)
    {
        if (limit == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }
        EnsureNotDisposed();
        uint limitFlags = _limitFlags | JobObjectLimitActiveProcess;
        ApplyLimits(limitFlags, limit);
        _limitFlags = limitFlags;
        _activeProcessLimit = limit;
    }

    private void ApplyLimits(uint limitFlags, uint activeProcessLimit)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new()
        {
            BasicLimitInformation = new()
            {
                LimitFlags = limitFlags,
                ActiveProcessLimit = activeProcessLimit,
            },
        };
        if (!SetInformationJobObject(
                _handle,
                JobObjectExtendedLimitInformationClass,
                ref info,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "failed to configure job object");
        }
    }

    private void EnsureNotDisposed()
    {
        if (_handle == IntPtr.Zero)
        {
            throw new ObjectDisposedException(nameof(JobObject));
        }
    }

    internal IntPtr Handle
    {
        get
        {
            if (_handle == IntPtr.Zero)
            {
                throw new ObjectDisposedException(nameof(JobObject));
            }
            return _handle;
        }
    }

    internal void Terminate(uint exitCode)
    {
        if (_handle == IntPtr.Zero)
        {
            throw new ObjectDisposedException(nameof(JobObject));
        }
        if (!TerminateJobObject(_handle, exitCode))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to terminate job object");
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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        IntPtr hJob,
        int infoClass,
        ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION lpJobObjectInfo,
        uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }
}

/// <summary>
/// Process created atomically inside a <see cref="JobObject"/> using
/// PROC_THREAD_ATTRIBUTE_JOB_LIST. Standard streams are redirected through
/// dedicated pipes whose handles are the only handles inherited by the child.
/// </summary>
internal sealed class JobProcess : IDisposable
{
    private const uint WaitObject0 = 0x00000000;
    private const uint WaitTimeout = 0x00000102;
    private const nuint ProcThreadAttributeJobList = 0x0002000D;
    private const nuint ProcThreadAttributeHandleList = 0x00020002;
    private const int ProcessAttributeCount = 2;
    private const uint StartfUseStdHandles = 0x00000100;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint DetachedProcess = 0x00000008;
    private const uint HandleFlagInherit = 0x00000001;
    private const uint DuplicateSameAccess = 0x00000002;
    private const uint HeapZeroMemory = 0x00000008;

    private readonly JobObject _job;
    private readonly SafeProcessHandle _processHandle;
    private readonly ProcessWaitHandle _waitHandle;
    private readonly int _id;
    private readonly StreamWriter _standardInput;
    private readonly StreamReader _standardOutput;
    private readonly StreamReader _standardError;
    private bool _disposed;

    private JobProcess(
        JobObject job,
        SafeProcessHandle processHandle,
        ProcessWaitHandle waitHandle,
        int id,
        StreamWriter standardInput,
        StreamReader standardOutput,
        StreamReader standardError)
    {
        _job = job;
        _processHandle = processHandle;
        _waitHandle = waitHandle;
        _id = id;
        _standardInput = standardInput;
        _standardOutput = standardOutput;
        _standardError = standardError;
    }

    public int Id
    {
        get
        {
            ThrowIfDisposed();
            return _id;
        }
    }

    public StreamWriter StandardInput
    {
        get
        {
            ThrowIfDisposed();
            return _standardInput;
        }
    }

    public StreamReader StandardOutput
    {
        get
        {
            ThrowIfDisposed();
            return _standardOutput;
        }
    }

    public StreamReader StandardError
    {
        get
        {
            ThrowIfDisposed();
            return _standardError;
        }
    }

    public bool HasExited
    {
        get
        {
            ThrowIfDisposed();
            uint result = WaitForSingleObject(_processHandle, 0);
            if (result == WaitObject0)
            {
                return true;
            }
            if (result == WaitTimeout)
            {
                return false;
            }
            throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to query process state");
        }
    }

    public int ExitCode
    {
        get
        {
            ThrowIfDisposed();
            if (!HasExited)
            {
                throw new InvalidOperationException("process has not exited");
            }
            if (!GetExitCodeProcess(_processHandle, out uint exitCode))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to get process exit code");
            }
            return unchecked((int)exitCode);
        }
    }

    public DateTime ExitTimeUtc
    {
        get
        {
            ThrowIfDisposed();
            if (!GetProcessTimes(_processHandle, out _, out FILETIME exitTime, out _, out _))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to get process exit time");
            }
            long fileTime = ((long)exitTime.dwHighDateTime << 32) | exitTime.dwLowDateTime;
            if (fileTime <= 0)
            {
                throw new InvalidOperationException("process has not exited");
            }
            return DateTime.FromFileTimeUtc(fileTime);
        }
    }

    public static JobProcess Start(ProcessStartInfo startInfo, JobObject job, IntPtr userToken = default)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        ArgumentNullException.ThrowIfNull(job);

        if (string.IsNullOrWhiteSpace(startInfo.FileName))
        {
            throw new InvalidOperationException("process file name is empty");
        }
        if (startInfo.UseShellExecute)
        {
            throw new NotSupportedException("UseShellExecute is not supported");
        }
        if (!startInfo.RedirectStandardInput ||
            !startInfo.RedirectStandardOutput ||
            !startInfo.RedirectStandardError)
        {
            throw new NotSupportedException("standard input, output, and error must be redirected");
        }

        IntPtr jobHandle = job.Handle;
        string commandLineText = BuildCommandLine(startInfo);

        IntPtr stdinRead = IntPtr.Zero;
        IntPtr stdinWrite = IntPtr.Zero;
        IntPtr stdoutRead = IntPtr.Zero;
        IntPtr stdoutWrite = IntPtr.Zero;
        IntPtr stderrRead = IntPtr.Zero;
        IntPtr stderrWrite = IntPtr.Zero;
        IntPtr attributeList = IntPtr.Zero;
        IntPtr jobListBuffer = IntPtr.Zero;
        IntPtr handleListBuffer = IntPtr.Zero;
        IntPtr rawProcess = IntPtr.Zero;
        IntPtr rawThread = IntPtr.Zero;
        bool processCreated = false;
        SafeProcessHandle? processHandle = null;
        ProcessWaitHandle? waitHandle = null;
        FileStream? stdinStream = null;
        FileStream? stdoutStream = null;
        FileStream? stderrStream = null;

        try
        {
            CreateInheritablePipe(out stdinRead, out stdinWrite);
            CreateInheritablePipe(out stdoutRead, out stdoutWrite);
            CreateInheritablePipe(out stderrRead, out stderrWrite);
            SetNonInheritable(stdinWrite);
            SetNonInheritable(stdoutRead);
            SetNonInheritable(stderrRead);

            jobListBuffer = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(jobListBuffer, 0, jobHandle);

            IntPtr[] inheritedHandles = [stdinRead, stdoutWrite, stderrWrite];
            handleListBuffer = Marshal.AllocHGlobal(inheritedHandles.Length * IntPtr.Size);
            for (int i = 0; i < inheritedHandles.Length; i++)
            {
                Marshal.WriteIntPtr(handleListBuffer, i * IntPtr.Size, inheritedHandles[i]);
            }

            attributeList = CreateAttributeList();
            if (!UpdateProcThreadAttribute(
                    attributeList,
                    0,
                    ProcThreadAttributeJobList,
                    jobListBuffer,
                    (nuint)IntPtr.Size,
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to add job list attribute");
            }
            if (!UpdateProcThreadAttribute(
                    attributeList,
                    0,
                    ProcThreadAttributeHandleList,
                    handleListBuffer,
                    (nuint)(inheritedHandles.Length * IntPtr.Size),
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to add handle list attribute");
            }

            STARTUPINFOEX startupInfo = new();
            startupInfo.StartupInfo.cb = (uint)Marshal.SizeOf<STARTUPINFOEX>();
            startupInfo.StartupInfo.dwFlags = StartfUseStdHandles;
            startupInfo.StartupInfo.hStdInput = stdinRead;
            startupInfo.StartupInfo.hStdOutput = stdoutWrite;
            startupInfo.StartupInfo.hStdError = stderrWrite;
            startupInfo.lpAttributeList = attributeList;

            uint creationFlags = ExtendedStartupInfoPresent;
            if (startInfo.CreateNoWindow)
            {
                // All standard streams are redirected via pipes, so the
                // console process does not need a console. DETACHED_PROCESS
                // avoids creating a hidden conhost.exe and keeps the job's
                // single active process slot occupied only by the core.
                creationFlags |= DetachedProcess;
            }

            StringBuilder commandLine = new(
                commandLineText,
                Math.Max(256, commandLineText.Length + 1));
            PROCESS_INFORMATION processInfo;
            bool created;
            if (userToken == IntPtr.Zero)
            {
                created = CreateProcessW(
                    IntPtr.Zero,
                    commandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    true,
                    creationFlags,
                    IntPtr.Zero,
                    startInfo.WorkingDirectory.Length == 0 ? null : startInfo.WorkingDirectory,
                    ref startupInfo,
                    out processInfo);
            }
            else
            {
                created = CreateProcessAsUserW(
                    userToken,
                    IntPtr.Zero,
                    commandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    true,
                    creationFlags,
                    IntPtr.Zero,
                    startInfo.WorkingDirectory.Length == 0 ? null : startInfo.WorkingDirectory,
                    ref startupInfo,
                    out processInfo);
            }
            if (!created)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to create process");
            }

            processCreated = true;
            rawProcess = processInfo.hProcess;
            rawThread = processInfo.hThread;
            CloseHandleIfNonZero(ref rawThread);

            // The child owns its ends of the pipes now; close our copies so EOF
            // and broken-pipe behavior work correctly.
            CloseHandleIfNonZero(ref stdinRead);
            CloseHandleIfNonZero(ref stdoutWrite);
            CloseHandleIfNonZero(ref stderrWrite);

            processHandle = new SafeProcessHandle(rawProcess, ownsHandle: true);
            rawProcess = IntPtr.Zero;
            stdinStream = OpenStream(TakeHandle(ref stdinWrite), FileAccess.Write);
            stdoutStream = OpenStream(TakeHandle(ref stdoutRead), FileAccess.Read);
            stderrStream = OpenStream(TakeHandle(ref stderrRead), FileAccess.Read);
            waitHandle = new ProcessWaitHandle(processHandle);

            StreamWriter standardInput = new(
                stdinStream,
                startInfo.StandardInputEncoding ?? new UTF8Encoding(false),
                4096,
                leaveOpen: false)
            {
                AutoFlush = true,
            };
            StreamReader standardOutput = new(
                stdoutStream,
                startInfo.StandardOutputEncoding ?? Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                bufferSize: 4096,
                leaveOpen: false);
            StreamReader standardError = new(
                stderrStream,
                startInfo.StandardErrorEncoding ?? Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                bufferSize: 4096,
                leaveOpen: false);

            JobProcess process = new(
                job,
                processHandle,
                waitHandle,
                unchecked((int)processInfo.dwProcessId),
                standardInput,
                standardOutput,
                standardError);
            processHandle = null;
            waitHandle = null;
            stdinStream = null;
            stdoutStream = null;
            stderrStream = null;
            return process;
        }
        catch
        {
            if (processCreated)
            {
                try
                {
                    job.Terminate(1);
                }
                catch (Exception)
                {
                }
            }
            waitHandle?.Dispose();
            processHandle?.Dispose();
            stdinStream?.Dispose();
            stdoutStream?.Dispose();
            stderrStream?.Dispose();
            throw;
        }
        finally
        {
            CloseHandleIfNonZero(ref stdinRead);
            CloseHandleIfNonZero(ref stdinWrite);
            CloseHandleIfNonZero(ref stdoutRead);
            CloseHandleIfNonZero(ref stdoutWrite);
            CloseHandleIfNonZero(ref stderrRead);
            CloseHandleIfNonZero(ref stderrWrite);
            CloseHandleIfNonZero(ref rawProcess);
            CloseHandleIfNonZero(ref rawThread);
            if (attributeList != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attributeList);
                HeapFree(GetProcessHeap(), 0, attributeList);
            }
            if (jobListBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(jobListBuffer);
            }
            if (handleListBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(handleListBuffer);
            }
        }
    }

    public bool WaitForExit(int timeoutMilliseconds = -1)
    {
        ThrowIfDisposed();
        if (timeoutMilliseconds < -1)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
        }
        uint result = WaitForSingleObject(_processHandle, unchecked((uint)timeoutMilliseconds));
        if (result == WaitObject0)
        {
            return true;
        }
        if (result == WaitTimeout)
        {
            return false;
        }
        throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to wait for process exit");
    }

    public async Task WaitForExitAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (HasExited)
        {
            return;
        }

        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration registration = cancellationToken.Register(
            static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(),
            completion);
        RegisteredWaitHandle registered = ThreadPool.RegisterWaitForSingleObject(
            _waitHandle,
            static (state, _) => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
            completion,
            Timeout.Infinite,
            executeOnlyOnce: true);
        try
        {
            await completion.Task.ConfigureAwait(false);
        }
        finally
        {
            registered.Unregister(null);
        }
    }

    public void KillTree()
    {
        ThrowIfDisposed();
        if (HasExited)
        {
            return;
        }
        try
        {
            _job.Terminate(1);
        }
        catch (Win32Exception) when (HasExited)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _standardInput.Dispose();
        _standardOutput.Dispose();
        _standardError.Dispose();
        _waitHandle.Dispose();
        _processHandle.Dispose();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(JobProcess));
        }
    }

    private static string BuildCommandLine(ProcessStartInfo startInfo)
    {
        StringBuilder builder = new();
        AppendQuotedArgument(builder, startInfo.FileName);
        if (startInfo.ArgumentList.Count > 0)
        {
            foreach (string argument in startInfo.ArgumentList)
            {
                AppendQuotedArgument(builder, argument);
            }
        }
        else if (!string.IsNullOrEmpty(startInfo.Arguments))
        {
            builder.Append(' ');
            builder.Append(startInfo.Arguments);
        }
        return builder.ToString();
    }

    private static void AppendQuotedArgument(StringBuilder builder, string argument)
    {
        if (builder.Length > 0)
        {
            builder.Append(' ');
        }
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0)
        {
            builder.Append(argument);
            return;
        }

        builder.Append('"');
        int backslashes = 0;
        foreach (char character in argument)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }
            if (character == '"')
            {
                builder.Append('\\', (backslashes * 2) + 1);
                builder.Append('"');
                backslashes = 0;
                continue;
            }
            if (backslashes > 0)
            {
                builder.Append('\\', backslashes);
                backslashes = 0;
            }
            builder.Append(character);
        }
        if (backslashes > 0)
        {
            builder.Append('\\', backslashes * 2);
        }
        builder.Append('"');
    }

    private static void CreateInheritablePipe(out IntPtr readPipe, out IntPtr writePipe)
    {
        SECURITY_ATTRIBUTES attributes = new()
        {
            nLength = (uint)Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
            bInheritHandle = true,
        };
        if (!CreatePipe(out readPipe, out writePipe, ref attributes, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to create process pipe");
        }
    }

    private static void SetNonInheritable(IntPtr handle)
    {
        if (!SetHandleInformation(handle, HandleFlagInherit, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to configure process pipe handle");
        }
    }

    private static IntPtr CreateAttributeList()
    {
        nuint size = 0;
        InitializeProcThreadAttributeList(IntPtr.Zero, ProcessAttributeCount, 0, ref size);
        if (size == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to size process attribute list");
        }

        IntPtr attributeList = HeapAlloc(GetProcessHeap(), HeapZeroMemory, size);
        if (attributeList == IntPtr.Zero)
        {
            throw new OutOfMemoryException("failed to allocate process attribute list");
        }
        if (!InitializeProcThreadAttributeList(attributeList, ProcessAttributeCount, 0, ref size))
        {
            int error = Marshal.GetLastWin32Error();
            HeapFree(GetProcessHeap(), 0, attributeList);
            throw new Win32Exception(error, "failed to initialize process attribute list");
        }
        return attributeList;
    }

    private static FileStream OpenStream(IntPtr handle, FileAccess access)
    {
        SafeFileHandle safeHandle = new(handle, ownsHandle: true);
        try
        {
            return new FileStream(safeHandle, access, 4096, isAsync: false);
        }
        catch
        {
            safeHandle.Dispose();
            throw;
        }
    }

    private static IntPtr TakeHandle(ref IntPtr handle)
    {
        IntPtr value = handle;
        handle = IntPtr.Zero;
        return value;
    }

    private static void CloseHandleIfNonZero(ref IntPtr handle)
    {
        IntPtr value = handle;
        handle = IntPtr.Zero;
        if (value != IntPtr.Zero)
        {
            CloseHandle(value);
        }
    }

    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(SafeProcessHandle processHandle)
        {
            bool added = false;
            processHandle.DangerousAddRef(ref added);
            try
            {
                if (!DuplicateHandle(
                        GetCurrentProcess(),
                        processHandle.DangerousGetHandle(),
                        GetCurrentProcess(),
                        out IntPtr duplicate,
                        0,
                        false,
                        DuplicateSameAccess))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to duplicate process handle");
                }
                SafeWaitHandle = new SafeWaitHandle(duplicate, ownsHandle: true);
            }
            finally
            {
                if (added)
                {
                    processHandle.DangerousRelease();
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public uint nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFO
    {
        public uint cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public uint dwX;
        public uint dwY;
        public uint dwXSize;
        public uint dwYSize;
        public uint dwXCountChars;
        public uint dwYCountChars;
        public uint dwFillAttribute;
        public uint dwFlags;
        public ushort wShowWindow;
        public ushort cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetProcessHeap();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr HeapAlloc(IntPtr hHeap, uint dwFlags, nuint dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HeapFree(IntPtr hHeap, uint dwFlags, IntPtr lpMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreatePipe(
        out IntPtr hReadPipe,
        out IntPtr hWritePipe,
        ref SECURITY_ATTRIBUTES lpPipeAttributes,
        uint nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeProcThreadAttributeList(
        IntPtr lpAttributeList,
        int dwAttributeCount,
        uint dwFlags,
        ref nuint lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateProcThreadAttribute(
        IntPtr lpAttributeList,
        uint dwFlags,
        nuint attribute,
        IntPtr lpValue,
        nuint cbSize,
        IntPtr lpPreviousValue,
        IntPtr lpReturnSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(
        IntPtr lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOEX lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUserW(
        IntPtr hToken,
        IntPtr lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOEX lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateHandle(
        IntPtr hSourceProcessHandle,
        IntPtr hSourceHandle,
        IntPtr hTargetProcessHandle,
        out IntPtr lpTargetHandle,
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        uint dwOptions);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle hProcess, out uint lpExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(
        SafeProcessHandle hProcess,
        out FILETIME lpCreationTime,
        out FILETIME lpExitTime,
        out FILETIME lpKernelTime,
        out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
