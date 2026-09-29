namespace MultiBar.Core.Tasks;

/// <summary>
/// Decides which taskbar button a window or pin belongs to, the way Windows groups them:
/// by AppUserModelID when an app sets one, otherwise by executable path.
/// </summary>
public static class AppIdentity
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
}
