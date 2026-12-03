using System.Text.Json;
using System.Text.Json.Serialization;

namespace SteamStatResetter.Services;

/// <param name="ProtectedAppIds">Games marked "never reset"; the app refuses to tick or reset these.</param>
/// <param name="AcceptedNoticeVersion">Version of the first-run notice the user accepted; 0 means never shown.</param>
public sealed record Settings(string ApiKey = "", string SteamId = "", List<uint>? ProtectedAppIds = null, int AcceptedNoticeVersion = 0);

/// <summary>Settings and the reset history, kept under %APPDATA%\SteamStatResetter.</summary>
public static class AppData
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SteamStatResetter");

    // Set when settings.json exists but could not be read, so saving would silently replace it
    // (and its protected-games list) with whatever this session holds.
    private static bool s_saveBlocked;

    private static string SettingsPath => Path.Combine(Folder, "settings.json");

    public static string HistoryPath => Path.Combine(Folder, "reset-history.log");

    /// <summary>Loads settings. <paramref name="warning"/> is set when an existing file could not be used.</summary>
    public static Settings LoadSettings(out string? warning)
    {
        warning = null;
        if (!File.Exists(SettingsPath))
            return new Settings();

        try
        {
            using var stream = File.OpenRead(SettingsPath);
            return JsonSerializer.Deserialize(stream, SettingsJson.Default.Settings) ?? new Settings();
        }
        catch (JsonException)
        {
            // Keep the damaged file so the protected list can be recovered by hand.
            var backup = Path.Combine(Folder, $"settings.{DateTime.Now:yyyyMMdd-HHmmss}.bad.json");
            try
            {
                File.Move(SettingsPath, backup);
                warning = $"settings.json was damaged and has been moved to {backup}. Your API key and protected games need re-entering.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                s_saveBlocked = true;
                warning = $"settings.json is damaged and could not be backed up ({e.Message}). Settings won't be saved this session.";
            }
            return new Settings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            s_saveBlocked = true;
            warning = $"settings.json could not be read ({e.Message}). Settings won't be saved this session so it isn't overwritten.";
            return new Settings();
        }
    }

    /// <summary>Writes settings atomically, so a crash mid-write can't leave a half-written file.</summary>
    public static void SaveSettings(Settings settings)
    {
        if (s_saveBlocked) return;

        Directory.CreateDirectory(Folder);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJson.Default.Settings));
        File.Move(temp, SettingsPath, overwrite: true);
    }

    public static void AppendHistory(string line)
    {
        Directory.CreateDirectory(Folder);
        File.AppendAllText(HistoryPath, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  {line}{Environment.NewLine}");
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
