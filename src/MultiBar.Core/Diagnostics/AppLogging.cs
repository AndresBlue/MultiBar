using ManagedShell.Common.Logging;
using ManagedShell.Common.Logging.Observers;
using MultiBar.Core.Settings;

namespace MultiBar.Core.Diagnostics;

/// <summary>
/// Sends ManagedShell's and MultiBar's log messages to %LocalAppData%\MultiBar\logs\MultiBar.log.
/// </summary>
public static class AppLogging
{
    private const long MaxLogBytes = 5 * 1024 * 1024;
    private static FileLog? _fileLog;

    public static string LogPath => Path.Combine(SettingsStore.DefaultDirectory, "logs", "MultiBar.log");

    public static void Start(bool debug)
    {
        if (_fileLog != null)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);

        // Keep one previous log instead of growing forever
        var info = new FileInfo(LogPath);
        if (info.Exists && info.Length > MaxLogBytes)
        {
            File.Move(LogPath, LogPath + ".old", overwrite: true);
        }

        ShellLogger.Severity = debug ? LogSeverity.Debug : LogSeverity.Info;
        _fileLog = new FileLog(LogPath);
        _fileLog.Open();
        ShellLogger.Attach(_fileLog, true);
        ShellLogger.Info($"MultiBar starting (pid {Environment.ProcessId}, {Environment.OSVersion})");
    }

    public static void Stop()
    {
        if (_fileLog == null)
        {
            return;
        }

        ShellLogger.Detach(_fileLog);
        _fileLog.Dispose();
        _fileLog = null;
    }
}
