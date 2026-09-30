using System.Text.Json;
using System.Text.Json.Serialization;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON, writing atomically so a crash never leaves a half-written file.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public SettingsStore(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    public static string DefaultDirectory =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MultiBar");

    public static SettingsStore CreateDefault() => new(System.IO.Path.Combine(DefaultDirectory, "settings.json"));

    public AppSettings Load()
    {
        if (!File.Exists(FilePath))
        {
            return new AppSettings();
        }

        try
        {
            string json = File.ReadAllText(FilePath);
            AppSettings settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

            // Dictionary comparers aren't serialized; restore case-insensitive keys
            settings.Monitors = new Dictionary<string, MonitorSettings>(settings.Monitors, StringComparer.OrdinalIgnoreCase);
            settings.TrayIconPromotion = new Dictionary<string, bool>(settings.TrayIconPromotion ?? new(), StringComparer.OrdinalIgnoreCase);
            return settings;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the unreadable file for inspection and start fresh
            string backup = FilePath + $".corrupt-{DateTime.Now:yyyyMMddHHmmss}";
            ShellLogger.Error($"SettingsStore: Unable to read {FilePath}, moving it to {backup}", e);
            TryMove(FilePath, backup);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        string? directory = System.IO.Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        if (File.Exists(FilePath) && File.ReadAllText(FilePath) == json)
        {
            return;
        }

        string tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, json);
        if (File.Exists(FilePath))
        {
            // Keep the previous version next to it, so a bad change can be undone by hand
            File.Replace(tempPath, FilePath, BackupPath);
        }
        else
        {
            File.Move(tempPath, FilePath);
        }
    }

    /// <summary>The settings as they were before the last change.</summary>
    public string BackupPath => FilePath + ".bak";

    private static void TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShellLogger.Warning($"SettingsStore: Unable to move {from}: {e.Message}");
        }
    }
}
