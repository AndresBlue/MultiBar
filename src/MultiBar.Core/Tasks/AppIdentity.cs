using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace MultiBar.Core.Tasks;

/// <summary>
/// Decides which taskbar button a window or pin belongs to, the way Windows groups them:
/// by AppUserModelID when an app sets one, otherwise by executable path.
/// </summary>
public static partial class AppIdentity
{
    /// <summary>
    /// Group key for a window. <paramref name="appUserModelId"/> is the window's (or its process's) explicit AUMID.
    /// </summary>
    public static string? GetGroupKey(string? appUserModelId, string? executablePath)
    {
        if (!string.IsNullOrWhiteSpace(appUserModelId))
        {
            return "aumid:" + appUserModelId.Trim().ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            return "exe:" + executablePath.Trim().ToLowerInvariant();
        }

        return null;
    }

    /// <summary>
    /// Group key for a window, based on the app ID Explorer itself uses (so process-wide AUMIDs are seen).
    /// Implicit app IDs (a known folder + path, or a plain path) become executable keys, which is how pins of
    /// shortcuts without an AUMID are keyed too.
    /// </summary>
    public static string? GetWindowGroupKey(IntPtr hwnd, string? windowAppUserModelId, string? executablePath)
    {
        string? appId = ApplicationResolver.GetAppIdForWindow(hwnd);
        if (!string.IsNullOrWhiteSpace(appId))
        {
            string? implicitPath = TryParseKnownFolderAppId(appId, out _, out _)
                ? ResolveKnownFolderAppId(appId)
                : Path.IsPathFullyQualified(appId) ? appId : null;

            if (implicitPath != null)
            {
                return GetGroupKey(null, implicitPath);
            }

            if (!TryParseKnownFolderAppId(appId, out _, out _))
            {
                return GetGroupKey(appId, null);
            }
        }

        return GetGroupKey(windowAppUserModelId, executablePath);
    }

    /// <summary>
    /// Desktop apps without an explicit AUMID appear in shell:AppsFolder with an ID made of a known folder and a
    /// relative path, e.g. <c>{6D809377-6AF0-444B-8957-A3773F02200E}\Notepad++\notepad++.exe</c>.
    /// </summary>
    public static bool TryParseKnownFolderAppId(string appId, out Guid knownFolder, out string relativePath)
    {
        Match match = KnownFolderAppIdRegex().Match(appId ?? string.Empty);
        if (match.Success && Guid.TryParse(match.Groups[1].Value, out knownFolder))
        {
            relativePath = match.Groups[2].Value;
            return true;
        }

        knownFolder = Guid.Empty;
        relativePath = string.Empty;
        return false;
    }

    /// <summary>
    /// Returns the executable a known-folder app ID points to, or null if it isn't one or doesn't exist.
    /// </summary>
    public static string? ResolveKnownFolderAppId(string appId)
    {
        if (!TryParseKnownFolderAppId(appId, out Guid folderId, out string relativePath))
        {
            return null;
        }

        if (SHGetKnownFolderPath(ref folderId, 0, IntPtr.Zero, out IntPtr pathPtr) != 0)
        {
            return null;
        }

        try
        {
            string path = Path.Combine(Marshal.PtrToStringUni(pathPtr) ?? string.Empty, relativePath);
            return File.Exists(path) ? path : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pathPtr);
        }
    }

    [GeneratedRegex(@"^\{([0-9A-Fa-f-]{36})\}\\(.+)$")]
    private static partial Regex KnownFolderAppIdRegex();

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid folderId, uint flags, IntPtr token, out IntPtr path);
}
