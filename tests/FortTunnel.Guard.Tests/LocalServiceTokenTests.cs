using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FortTunnel.Guard.Native;
using FortTunnel.Native;
using Xunit;

namespace FortTunnel.Guard.Tests;

public sealed class LocalServiceTokenTests
{
    [Fact]
    public async Task CoreRunsAsRestrictedLowIntegrityLocalService()
    {
        try
        {
            using LocalServiceToken probe = LocalServiceToken.Create();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 5 or 1300 or 1314)
        {
            // The test process cannot enable the token privileges (SeTcbPrivilege
            // in particular) that the LocalSystem guard service always has.
            return;
        }

        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ft-local-service-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "service.yaml"), "marker-line\n");

            string systemDirectory = Environment.SystemDirectory;
            string whoamiOutput = await RunAsLocalServiceAsync(
                Path.Combine(systemDirectory, "whoami.exe"),
                "/user /groups /priv",
                root);
            Assert.Contains("S-1-5-19", whoamiOutput);
            Assert.DoesNotContain("S-1-5-18", whoamiOutput);
            Assert.Contains("S-1-16-4096", whoamiOutput);
            Assert.DoesNotContain("SeImpersonatePrivilege", whoamiOutput);

            string cmd = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            string yamlOutput = await RunAsLocalServiceAsync(cmd, "/d /c \"type service.yaml\"", root);
            Assert.Contains("marker-line", yamlOutput);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task<string> RunAsLocalServiceAsync(
        string fileName,
        string arguments,
        string workingDirectory)
    {
        ProcessStartInfo info = new()
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };

        using JobObject job = new();
        job.EnableKillOnJobClose();
        job.SetActiveProcessLimit(1);
        using LocalServiceToken token = LocalServiceToken.Create();
        using JobProcess process = JobProcess.Start(info, job, token.Handle);
        process.StandardInput.Close();
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(10000), "process timed out");
        string output = await outputTask;
        _ = await errorTask;
        return output;
    }
}
