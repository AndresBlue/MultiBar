using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MultiBar.Core.Settings;

namespace MultiBar.Core.Services;

/// <summary>Exit codes of the bar process, which tell the <see cref="Supervisor"/> whether to start it again.</summary>
public static class ExitCodes
{
    /// <summary>The user (or Windows, when the session ends) closed MultiBar.</summary>
    public const int Intentional = 0;

    /// <summary>The app shut down without anyone asking it to.</summary>
    public const int Unexpected = 2;
}

/// <summary>
/// Keeps the bar running. A plain "MultiBar.exe" runs this: it starts the bar as a second process and starts it
/// again whenever it crashes, is killed or stops responding. It ends when the bar is closed on purpose.
/// Uses no UI types, so this process stays small.
/// </summary>
public static class Supervisor
{
    /// <summary>Argument that makes MultiBar.exe run the bar itself instead of the supervisor.</summary>
    public const string BarArgument = "--bar";

    /// <summary>Set by the bar's UI thread every couple of seconds while it is responsive.</summary>
    public const string HeartbeatEventName = @"Local\MultiBar.Heartbeat";

    private const string MutexName = @"Local\MultiBar.Supervisor";
    private const int PollMilliseconds = 1000;

    /// <summary>Polls without a heartbeat before a bar that was responding counts as hung.</summary>
    private const int HangPolls = 30;

    /// <summary>The same, before its first heartbeat (starting up right after logon can be slow).</summary>
    private const int StartupPolls = 180;

    private const long MaxLogBytes = 1024 * 1024;

    public static string LogPath => Path.Combine(SettingsStore.DefaultDirectory, "logs", "Supervisor.log");

    /// <summary>
    /// Runs until the bar exits on purpose. <paramref name="arguments"/> are passed on to the bar.
    /// </summary>
    public static int Run(string executablePath, IReadOnlyList<string> arguments)
    {
        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // Another supervisor is already looking after the bar
            return ExitCodes.Intentional;
        }

        using var heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, HeartbeatEventName);
        var policy = new RestartPolicy();
        Log($"Supervisor started (pid {Environment.ProcessId})");

        while (true)
        {
            heartbeat.Reset();

            try
            {
                using Process bar = StartBar(executablePath, arguments);
                if (!WaitForExit(bar, heartbeat))
                {
                    Log($"The bar (pid {bar.Id}) stopped responding; ending it");
                    bar.Kill();
                    bar.WaitForExit(5000);
                }
                else if (bar.ExitCode == ExitCodes.Intentional)
                {
                    Log("The bar was closed; supervisor exiting");
                    return ExitCodes.Intentional;
                }
                else
                {
                    Log($"The bar (pid {bar.Id}) exited unexpectedly with code 0x{bar.ExitCode:X}");
                }
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
            {
                Log($"Problem running the bar: {e.Message}");
            }

            if (IsWindowsShuttingDown)
            {
                return ExitCodes.Intentional;
            }

            TimeSpan delay = policy.NextDelay(DateTime.UtcNow);
            Log($"Starting the bar again in {delay.TotalSeconds:0} s");
            Thread.Sleep(delay);
        }
    }

    private static Process StartBar(string executablePath, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(executablePath) { UseShellExecute = false };
        start.ArgumentList.Add(BarArgument);
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start) ?? throw new InvalidOperationException("The bar process didn't start");
    }

    /// <summary>
    /// Waits for the bar to exit. Returns false if it stopped sending heartbeats instead (it is hung).
    /// Missed polls are counted rather than time, so resuming from sleep doesn't look like a hang.
    /// </summary>
    private static bool WaitForExit(Process bar, EventWaitHandle heartbeat)
    {
        var monitor = new HeartbeatMonitor(StartupPolls, HangPolls);

        while (!bar.WaitForExit(PollMilliseconds))
        {
            bool wasResponding = monitor.IsResponding;
            if (monitor.Poll(heartbeat.WaitOne(0)))
            {
                return false;
            }

            if (!wasResponding && monitor.IsResponding)
            {
                Log($"The bar (pid {bar.Id}) is up and responding");
            }
        }

        return true;
    }

    private static bool IsWindowsShuttingDown => GetSystemMetrics(0x2000 /* SM_SHUTTINGDOWN */) != 0;

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > MaxLogBytes)
            {
                File.Move(LogPath, LogPath + ".old", overwrite: true);
            }

            File.AppendAllText(LogPath, $"[{DateTime.Now:dd-MM-yyyy HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Logging must never stop the supervisor
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}

/// <summary>
/// Decides from the bar's heartbeats whether it has hung. It is polled at a fixed rate and counts polls without a
/// heartbeat, not elapsed time, so a computer that slept for hours doesn't make the bar look hung.
/// </summary>
public sealed class HeartbeatMonitor
{
    private readonly int _startupPolls;
    private readonly int _hangPolls;
    private int _missed;

    /// <param name="startupPolls">Polls a bar may take to send its first heartbeat.</param>
    /// <param name="hangPolls">Polls without a heartbeat after which a bar that was responding counts as hung.</param>
    public HeartbeatMonitor(int startupPolls, int hangPolls)
    {
        _startupPolls = startupPolls;
        _hangPolls = hangPolls;
    }

    /// <summary>Whether the bar has sent a heartbeat yet.</summary>
    public bool IsResponding { get; private set; }

    /// <summary>
    /// Records one poll; <paramref name="heartbeat"/> says whether a heartbeat arrived since the last one.
    /// Returns true when the bar should be considered hung.
    /// </summary>
    public bool Poll(bool heartbeat)
    {
        if (heartbeat)
        {
            IsResponding = true;
            _missed = 0;
            return false;
        }

        return ++_missed >= (IsResponding ? _hangPolls : _startupPolls);
    }
}

/// <summary>
/// How long the supervisor waits before starting the bar again: almost at once, unless it keeps failing.
/// </summary>
public sealed class RestartPolicy
{
    public static readonly TimeSpan QuickDelay = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan SlowDelay = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(2);
    private const int QuickRestarts = 5;

    private readonly Queue<DateTime> _restarts = new();

    /// <summary>
    /// Records a restart at <paramref name="now"/> and returns the delay before it. After five restarts within
    /// two minutes the bar is clearly failing at startup, so further attempts are spaced out.
    /// </summary>
    public TimeSpan NextDelay(DateTime now)
    {
        while (_restarts.Count > 0 && now - _restarts.Peek() > Window)
        {
            _restarts.Dequeue();
        }

        _restarts.Enqueue(now);
        return _restarts.Count > QuickRestarts ? SlowDelay : QuickDelay;
    }
}
