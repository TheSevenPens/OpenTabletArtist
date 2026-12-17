using System.Diagnostics;
using System.IO;
using System.Linq;
using OpenTabletArtist.Domain;
using OtdInterop;

namespace OpenTabletArtist.Services;

/// <summary>
/// Owns the OTD daemon process lifecycle: locating the built exe, launching, stopping,
/// and resolving process paths. Extracted from <c>MainViewModel</c> so the process/
/// filesystem seam is isolated behind an interface (it can be faked in view-model tests,
/// and the daemon-process concerns live in one place).
/// </summary>
/// <remarks>
/// Also the library's <see cref="IDaemonProcessLocator"/>: the two facts OtdInterop needs about a running
/// daemon -- which executable a process id belongs to, and which one is running when the connection
/// cannot say -- are already here, and they are facts rather than decisions. What stays on this side of
/// the line is everything around them: which executable the app expects, whether the app installed it,
/// and whether the user is asked before it is stopped.
/// </remarks>
public interface IDaemonLifecycleService : IDaemonProcessLocator
{
    /// <summary>Preferred daemon executable, resolved once at application startup. Null if none is present.</summary>
    string? ExpectedExePath();

    /// <summary>Daemon exe to launch: the expected build, falling back to a running instance's path. Null if none found.</summary>
    string? FindExe();

    /// <summary>True when <paramref name="path"/> is a daemon this project produced (bundled release copy
    /// or submodule dev build), as opposed to an OTD installed on the system that we merely drive. An
    /// adopted install is a daemon the user owns, so destructive actions on it stay behind a confirmation
    /// even though we resolved and launched it. See docs/design/official-otd-release.md.</summary>
    bool IsAppManaged(string? path);

    /// <summary>True if any OTD daemon process is currently running.</summary>
    bool IsRunning();

    /// <summary>True when a daemon is bundled with this build of the app (<c>&lt;app&gt;/Daemon/</c>), i.e.
    /// when "use the bundled daemon instead" is an offer we can actually honour. False on macOS today,
    /// where nothing is bundled.</summary>
    bool HasBundledDaemon();

    /// <summary>Launches the daemon with no window, if an exe can be found. Waits briefly to catch the
    /// case where it starts and exits immediately — a daemon that is present but can't run (a missing
    /// .NET runtime for a framework-dependent build, a broken install) otherwise shows up only as a
    /// silent 30-second connect timeout, which says nothing about what went wrong. A healthy daemon always
    /// takes the whole of that wait, so it must not hold up the caller's thread, which is the UI's.</summary>
    /// <returns>The problem to report, or null when the daemon was launched and is still alive (or when
    /// there was nothing to launch — the caller already reports that as "exe missing").</returns>
    /// <param name="executablePath">The pinned connected executable for a restart, or null for the startup selection.</param>
    Task<string?> LaunchAsync(string? executablePath = null);

    /// <summary>
    /// Kills ONE daemon process by id (best effort) — the one we are connected to. Prefer this over
    /// <see cref="StopAll"/> wherever the pid is known: Stop should stop the daemon this app is talking
    /// to, not every process that happens to share its name (#601).
    /// </summary>
    /// <returns>True if the process is gone (killed, or already not running); false if it could not be
    /// stopped, or if the pid turned out not to be a daemon at all.</returns>
    bool Stop(int processId);

    /// <summary>Kills all running OTD daemon processes (best effort). The fallback for when the connected
    /// daemon's pid isn't known — on Linux, where the pipe→pid lookup is unavailable and the daemon is
    /// effectively a singleton anyway.</summary>
    void StopAll();

    /// <summary>The version stamped on the daemon executable at <paramref name="executablePath"/>, or ""
    /// if none can be read. The daemon doesn't report its version over RPC, so this is where the version
    /// rule (#1042) gets the one fact it turns on. A seam because the answer is a property of a file a
    /// test's fake daemon doesn't have; the default is the real read, so only a fake that wants a particular
    /// version overrides it.</summary>
    string ReadVersion(string executablePath) => Domain.DaemonVersion.Read(executablePath);
}

/// <inheritdoc />
public class DaemonLifecycleService : IDaemonLifecycleService
{
    private const string ProcessName = "OpenTabletDriver.Daemon";

    private readonly string? _startupPath =
        DaemonExePaths.Candidates(AppContext.BaseDirectory).FirstOrDefault(File.Exists);
    public string? ExpectedExePath() => _startupPath;

    public bool IsAppManaged(string? path) => DaemonExePaths.IsAppManaged(AppContext.BaseDirectory, path);

    public string? FindExe()
    {
        var expected = ExpectedExePath();
        if (expected != null) return expected;

        // Fallback: if a daemon is already running, use its path.
        foreach (var proc in Process.GetProcessesByName(ProcessName))
        {
            try { var p = proc.MainModule?.FileName; if (p != null) return p; }
            catch (Exception ex) { AppLog.Debug($"Couldn't read a running daemon's exe path (pid {proc.Id}).", ex); }
        }
        return null;
    }

    public bool IsRunning() => Process.GetProcessesByName(ProcessName).Length > 0;

    public bool HasBundledDaemon() => File.Exists(DaemonExePaths.BundledPath(AppContext.BaseDirectory));

    /// <summary>How long to watch a freshly started daemon before assuming it is alive. Long enough to
    /// catch an apphost bailing out (that happens in tens of milliseconds), short enough not to be felt
    /// on the Start button.</summary>
    private static readonly TimeSpan EarlyExitWindow = TimeSpan.FromSeconds(2);

    public async Task<string?> LaunchAsync(string? executablePath = null)
    {
        var daemonPath = executablePath ?? FindExe();
        if (daemonPath == null) return null;   // "nothing to launch" is the caller's own message

        Process? proc;
        try
        {
            proc = Process.Start(new ProcessStartInfo(daemonPath)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(daemonPath) ?? "",
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Couldn't start the daemon at {daemonPath}.", ex);
            return $"The daemon at {daemonPath} couldn't be started: {ex.Message}";
        }

        if (proc == null) return $"The daemon at {daemonPath} couldn't be started.";

        // Deliberately no stdout/stderr redirection: the pipes would outlive this call for a healthy
        // daemon, and tearing them down when OTA quits can break a daemon that was working fine. The exit
        // code plus the path is enough to stop the failure being invisible.
        try
        {
            using var window = new CancellationTokenSource(EarlyExitWindow);
            try { await proc.WaitForExitAsync(window.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return null; }   // still running — the normal path

            AppLog.Warn($"The daemon at {daemonPath} exited immediately (exit code {proc.ExitCode}).");

            // The host has a specific exit code for "I found no runtime to run this", so say that
            // outright instead of offering it as one possibility among several (#786, D2). This is the
            // authoritative signal: it comes from the thing that actually resolves the runtime, and it
            // is right even when a directory listing suggests otherwise.
            if (Domain.DotnetRuntime.IsMissingRuntimeExit(proc.ExitCode))
            {
                return $"The daemon at {daemonPath} needs the .NET {Domain.DotnetRuntime.DaemonMajor} "
                     + "runtime, and this machine doesn't have it. Install \".NET Runtime "
                     + $"{Domain.DotnetRuntime.DaemonMajor}.0\" (x64) from Microsoft and try again. If "
                     + "you have another OpenTabletDriver that runs, start it yourself and OTA will "
                     + "connect to it.";
            }

            return $"The daemon at {daemonPath} started and exited immediately (exit code {proc.ExitCode}). "
                 + "It may be an incomplete install — reinstall or repair OpenTabletArtist, or start an "
                 + "OpenTabletDriver yourself and OTA will connect to it.";
        }
        catch (Exception ex)
        {
            // Couldn't observe it (permissions, already reaped) — don't turn a working start into an error.
            AppLog.Debug($"Couldn't watch the daemon at {daemonPath} for an early exit.", ex);
            return null;
        }
        finally { proc.Dispose(); }
    }

    public bool Stop(int processId)
    {
        try
        {
            using var proc = Process.GetProcessById(processId);
            // Process ids get recycled. Between the pipe→pid lookup and this call the daemon may have
            // exited and something else inherited its number, so confirm what we are about to kill really
            // is a daemon. Without this, a stale pid turns "Stop the daemon" into "kill an arbitrary
            // process", which is worse than the kill-by-name behaviour this replaces.
            if (!string.Equals(proc.ProcessName, ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                AppLog.Warn($"Not stopping pid {processId}: it is \"{proc.ProcessName}\", not {ProcessName}.");
                return false;
            }
            proc.Kill();
            return true;
        }
        catch (ArgumentException)
        {
            // No process with that id — it has already exited, which is the outcome Stop wanted.
            return true;
        }
        catch (Exception ex)
        {
            // A failed Kill means the Stop didn't fully take — worth a Warn, not a silent no-op (#21).
            AppLog.Warn($"Couldn't stop daemon process (pid {processId}).", ex);
            return false;
        }
    }

    public void StopAll()
    {
        foreach (var proc in Process.GetProcessesByName(ProcessName))
        {
            // A failed Kill means the Stop didn't fully take — worth a Warn, not a silent no-op (#21).
            try { proc.Kill(); }
            catch (Exception ex) { AppLog.Warn($"Couldn't stop daemon process (pid {proc.Id}).", ex); }
        }
    }

    public string? PathOf(int processId)
    {
        try
        {
            using var proc = Process.GetProcessById(processId);
            return proc.MainModule?.FileName;
        }
        catch (Exception ex)
        {
            // Reading another process's module path can fail (e.g. an elevated daemon) — expected, Debug (#21).
            AppLog.Debug($"Couldn't read daemon exe path for pid {processId}.", ex);
            return null;
        }
    }

    public string? SingleRunningDaemonPath()
    {
        var procs = Process.GetProcessesByName(ProcessName);
        try
        {
            // Only when unambiguous — with multiple daemons we can't tell which the pipe connects to.
            return procs.Length == 1 ? procs[0].MainModule?.FileName : null;
        }
        catch (Exception ex)
        {
            AppLog.Debug("Couldn't read the running daemon's exe path.", ex);
            return null;
        }
        finally { foreach (var p in procs) p.Dispose(); }
    }
}
