using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FortTunnel.Native;
using Xunit;

namespace FortTunnel.Launcher.Tests;

public sealed class JobProcessTests
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const int ProcessChildProcessPolicy = 13;
    private const uint JobObjectLimitActiveProcess = 0x00000008;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const uint NoChildProcessCreation = 0x00000001;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [Fact]
    public void JobLimitsAreOptInAndIndependent()
    {
        using JobObject job = new();
        Assert.Equal(
            0u,
            QueryJobLimits(job).BasicLimitInformation.LimitFlags);

        job.EnableKillOnJobClose();
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION afterKill = QueryJobLimits(job);
        Assert.Equal(
            JobObjectLimitKillOnJobClose,
            afterKill.BasicLimitInformation.LimitFlags & JobObjectLimitKillOnJobClose);
        Assert.Equal(
            0u,
            afterKill.BasicLimitInformation.LimitFlags & JobObjectLimitActiveProcess);

        job.SetActiveProcessLimit(3);
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION afterActive = QueryJobLimits(job);
        Assert.Equal(
            JobObjectLimitKillOnJobClose | JobObjectLimitActiveProcess,
            afterActive.BasicLimitInformation.LimitFlags);
        Assert.Equal(3u, afterActive.BasicLimitInformation.ActiveProcessLimit);
    }

    [Fact]
    public void StartedProcessOccupiesSingleActiveProcessSlot()
    {
        string cmd = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        ProcessStartInfo info = CreateStartInfo(
            cmd,
            "/d /c \"for /L %i in (1,1,50000000) do @rem\"");

        using JobObject job = new();
        job.EnableKillOnJobClose();
        job.SetActiveProcessLimit(1);
        using JobProcess process = JobProcess.Start(info, job);
        process.StandardInput.Close();
        try
        {
            JOBOBJECT_EXTENDED_LIMIT_INFORMATION jobInfo = QueryJobLimits(job);
            Assert.True(
                (jobInfo.BasicLimitInformation.LimitFlags &
                 (JobObjectLimitKillOnJobClose | JobObjectLimitActiveProcess)) ==
                (JobObjectLimitKillOnJobClose | JobObjectLimitActiveProcess),
                "unexpected job limit flags: " + jobInfo.BasicLimitInformation.LimitFlags);
            Assert.Equal(1u, jobInfo.BasicLimitInformation.ActiveProcessLimit);

            IntPtr handle = OpenProcess(
                ProcessQueryInformation | ProcessQueryLimitedInformation,
                false,
                process.Id);
            if (handle == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "failed to open core process");
            }
            try
            {
                if (!GetProcessMitigationPolicy(
                        handle,
                        ProcessChildProcessPolicy,
                        out uint flags,
                        (nuint)sizeof(uint)))
                {
                    throw new Win32Exception(
                        Marshal.GetLastWin32Error(),
                        "failed to query child process policy");
                }
                Assert.Equal(0u, flags & NoChildProcessCreation);
            }
            finally
            {
                CloseHandle(handle);
            }
        }
        finally
        {
            KillAndWait(process);
        }
    }

    [Fact]
    public void ChildProcessCreationIsBlockedByActiveProcessLimit()
    {
        string cmd = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        ProcessStartInfo info = CreateStartInfo(
            cmd,
            "/d /c \"ping -n 30 127.0.0.1 >nul\"");

        using JobObject job = new();
        job.SetActiveProcessLimit(1);
        using JobProcess process = JobProcess.Start(info, job);
        process.StandardInput.Close();
        try
        {
            Assert.True(
                process.WaitForExit(5000),
                "child process creation should fail instead of keeping cmd alive");
            Assert.NotEqual(0, process.ExitCode);
        }
        finally
        {
            KillAndWait(process);
        }
    }

    private static JOBOBJECT_EXTENDED_LIMIT_INFORMATION QueryJobLimits(JobObject job)
    {
        if (!QueryInformationJobObject(
                job.Handle,
                JobObjectExtendedLimitInformation,
                out JOBOBJECT_EXTENDED_LIMIT_INFORMATION jobInfo,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(),
                out _))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "failed to query job limits");
        }
        return jobInfo;
    }

    private static ProcessStartInfo CreateStartInfo(string fileName, string arguments)
    {
        return new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
    }

    private static void KillAndWait(JobProcess process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.KillTree();
            }
        }
        catch (Exception)
        {
        }
        process.WaitForExit(5000);
    }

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

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(
        IntPtr hJob,
        int infoClass,
        out JOBOBJECT_EXTENDED_LIMIT_INFORMATION info,
        uint length,
        out uint returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessMitigationPolicy(
        IntPtr hProcess,
        int mitigationPolicy,
        out uint lpBuffer,
        nuint dwLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
