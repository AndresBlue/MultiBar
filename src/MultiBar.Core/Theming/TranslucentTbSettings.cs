using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.Theming;

/// <summary>
/// Reads the look TranslucentTB (https://github.com/TranslucentTB/TranslucentTB) gives the primary taskbar,
/// so MultiBar's bars can match it.
/// </summary>
public static class TranslucentTbSettings
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static bool IsRunning
    {
        get
        {
            Process[] processes = Process.GetProcessesByName("TranslucentTB");
            foreach (Process process in processes)
            {
                process.Dispose();
            }

            return processes.Length > 0;
        }
    }

    /// <summary>
    /// TranslucentTB's settings.json: the Microsoft Store package's roaming folder, or the classic install's folders.
    /// </summary>
    public static string? FindSettingsFile()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string packages = Path.Combine(localAppData, "Packages");

        try
        {
            if (Directory.Exists(packages))
            {
                foreach (string package in Directory.EnumerateDirectories(packages, "*TranslucentTB*"))
                {
                    string candidate = Path.Combine(package, "RoamingState", "settings.json");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShellLogger.Debug($"TranslucentTbSettings: Can't list packages: {e.Message}");
        }

        foreach (string folder in new[] { localAppData, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) })
        {
            string candidate = Path.Combine(folder, "TranslucentTB", "settings.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// The desktop appearance (the taskbar's look when no window rule applies) if TranslucentTB is running.
    /// </summary>
    public static BarAppearance? ReadActiveAppearance()
    {
        if (!IsRunning || FindSettingsFile() is not string path)
        {
            return null;
        }

        try
        {
            return ParseDesktopAppearance(File.ReadAllText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShellLogger.Debug($"TranslucentTbSettings: Can't read {path}: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Parses the "desktop_appearance" section of TranslucentTB's settings.json (JSON with comments).
    /// Missing values use TranslucentTB's defaults.
    /// </summary>
    public static BarAppearance? ParseDesktopAppearance(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json.TrimStart('﻿'), JsonOptions);
            if (!document.RootElement.TryGetProperty("desktop_appearance", out JsonElement appearance) ||
                appearance.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string accent = appearance.TryGetProperty("accent", out JsonElement a) && a.ValueKind == JsonValueKind.String
                ? a.GetString()!
                : "clear";
            uint color = appearance.TryGetProperty("color", out JsonElement c) && c.ValueKind == JsonValueKind.String &&
                         TryParseColor(c.GetString()!, out uint parsed)
                ? parsed
                : 0x00000000;
            bool showLine = appearance.TryGetProperty("show_line", out JsonElement l) && l.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? l.GetBoolean()
                : true;

            return accent switch
            {
                "normal" => BarAppearance.WindowsDefault with { ShowLine = showLine },
                "opaque" => new BarAppearance(BarMaterial.Opaque, color | 0xFF000000, showLine),
                "blur" => new BarAppearance(BarMaterial.Blur, color, showLine),
                "acrylic" => new BarAppearance(BarMaterial.Acrylic, color, showLine),
                _ => new BarAppearance(BarMaterial.Clear, color, showLine)
            };
        }
        catch (JsonException e)
        {
            ShellLogger.Debug($"TranslucentTbSettings: Invalid settings: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Parses TranslucentTB's "#RGB", "#RGBA", "#RRGGBB" or "#RRGGBBAA" into 0xAARRGGBB.
    /// </summary>
    public static bool TryParseColor(string text, out uint argb)
    {
        argb = 0;
        string hex = text.Trim().TrimStart('#');
        if (hex.Length is 3 or 4)
        {
            // Short forms double each digit, as in CSS
            hex = string.Concat(hex.Select(ch => new string(ch, 2)));
        }

        if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
        {
            return false;
        }

        uint rgba = hex.Length == 6 ? (value << 8) | 0xFF : value;
        argb = (rgba >> 8) | ((rgba & 0xFF) << 24);
        return true;
    }
}
