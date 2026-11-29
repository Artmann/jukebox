using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.Server;

public sealed class SystemProcessFactory : IProcessFactory
{
    private readonly object jobObjectLock = new();
    private readonly ILauncherLog log;

    private bool jobObjectCreated;
    private WindowsJobObject? jobObject;

    public SystemProcessFactory()
        : this(NullLauncherLog.Instance)
    {
    }

    public SystemProcessFactory(ILauncherLog log)
    {
        ArgumentNullException.ThrowIfNull(log);

        this.log = log;
    }

    public string? GetExecutablePath(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);

            return process.MainModule?.FileName;
        }
        catch (Exception error)
            when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    public void KillById(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);

            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
        catch (Exception error)
            when (error is ArgumentException or InvalidOperationException
                or NotSupportedException or Win32Exception)
        {
        }
    }

    public IManagedProcess Start(ServerProcessStartInfo startInfo)
    {
        var process = new Process
        {
            EnableRaisingEvents = true,
            StartInfo = new ProcessStartInfo
            {
                Arguments = startInfo.Arguments,
                CreateNoWindow = true,
                FileName = startInfo.ExecutablePath,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                WorkingDirectory = startInfo.WorkingDirectory,
            },
        };

        foreach (var (name, value) in startInfo.Environment)
        {
            process.StartInfo.Environment[name] = value;
        }

        StreamWriter logWriter;

        try
        {
            var logStream = new FileStream(
                startInfo.LogFilePath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read);
            logWriter = new StreamWriter(logStream) { AutoFlush = true };
        }
        catch
        {
            process.Dispose();
            throw;
        }

        var logLock = new object();

        process.OutputDataReceived += (_, eventArguments) =>
            AppendLine(logWriter, logLock, eventArguments.Data);
        process.ErrorDataReceived += (_, eventArguments) =>
            AppendLine(logWriter, logLock, eventArguments.Data);

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException(
                    $"Process did not start: {startInfo.ExecutablePath}.");
            }
        }
        catch
        {
            logWriter.Dispose();
            process.Dispose();
            throw;
        }

        // The process keeps a reference to its job object. When the last
        // reference goes away the job's handle is finalized, and kill-on-close
        // would terminate a server that is still running.
        var job = AssignToJobObject(process);

        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        return new SystemManagedProcess(process, logWriter, logLock, job);
    }

    private WindowsJobObject? AssignToJobObject(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        WindowsJobObject? job;

        lock (jobObjectLock)
        {
            if (!jobObjectCreated)
            {
                jobObject = CreateJobObject();
                jobObjectCreated = true;
            }

            job = jobObject;
        }

        if (job is null)
        {
            return null;
        }

        try
        {
            job.Assign(process.Handle);
        }
        catch (Win32Exception error)
        {
            log.Error(
                $"{error.Message} If the launcher crashes, the server (PID {process.Id}) "
                + $"keeps running until the launcher starts again. Error code {error.NativeErrorCode}.");
        }

        return job;
    }

    [SupportedOSPlatform("windows")]
    private WindowsJobObject? CreateJobObject()
    {
        try
        {
            return new WindowsJobObject();
        }
        catch (Win32Exception error)
        {
            log.Error(
                $"{error.Message} If the launcher crashes, the server keeps running "
                + $"until the launcher starts again. Error code {error.NativeErrorCode}.");

            return null;
        }
    }

    private static void AppendLine(StreamWriter logWriter, object logLock, string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (logLock)
        {
            try
            {
                logWriter.WriteLine(line);
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
            }
        }
    }

    private sealed class SystemManagedProcess : IManagedProcess
    {
        private readonly WindowsJobObject? jobObject;
        private readonly object logLock;
        private readonly StreamWriter logWriter;
        private readonly Process process;

        public SystemManagedProcess(
            Process process,
            StreamWriter logWriter,
            object logLock,
            WindowsJobObject? jobObject)
        {
            this.jobObject = jobObject;
            this.process = process;
            this.logWriter = logWriter;
            this.logLock = logLock;
        }

        public int Id => process.Id;

        public void Dispose()
        {
            GC.KeepAlive(jobObject);
            process.Dispose();

            lock (logLock)
            {
                logWriter.Dispose();
            }
        }

        public void Kill()
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception error)
                when (error is InvalidOperationException or NotSupportedException
                    or Win32Exception)
            {
            }
        }

        public bool RequestGracefulExit()
        {
            var requested = CloseStandardInput();

            // Servers older than the stdin protocol only listen for signals,
            // which Windows can't send to a console-less child.
            if (!OperatingSystem.IsWindows())
            {
                requested = SendTerminateSignal() || requested;
            }

            return requested;
        }

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            // Process.WaitForExitAsync does not guarantee that redirected output has
            // finished being processed, unlike the parameterless synchronous
            // WaitForExit() overload. The process has already exited at this point, so
            // this call returns immediately, but it guarantees the OutputDataReceived
            // and ErrorDataReceived handlers have drained before we return, making it
            // safe to dispose the log writer afterward.
            process.WaitForExit();

            return process.ExitCode;
        }

        private bool CloseStandardInput()
        {
            try
            {
                process.StandardInput.Close();

                return true;
            }
            catch (Exception error)
                when (error is InvalidOperationException or IOException or ObjectDisposedException)
            {
                return false;
            }
        }

        private bool SendTerminateSignal()
        {
            try
            {
                using var kill = Process.Start(new ProcessStartInfo
                {
                    ArgumentList = { "-TERM", process.Id.ToString() },
                    CreateNoWindow = true,
                    FileName = "/bin/kill",
                    UseShellExecute = false,
                });

                if (kill is null)
                {
                    return false;
                }

                kill.WaitForExit(2000);

                return kill.ExitCode == 0;
            }
            catch (Exception error)
                when (error is InvalidOperationException or Win32Exception)
            {
                return false;
            }
        }
    }
}
