using System.Text.Json;
using System.Text.Json.Serialization;

namespace SteamStatResetter.Services;

/// <param name="ProtectedAppIds">Games marked "never reset"; the app refuses to tick or reset these.</param>
public sealed record Settings(string ApiKey = "", string SteamId = "", List<uint>? ProtectedAppIds = null);

/// <summary>Settings and the reset history, kept under %APPDATA%\SteamStatResetter.</summary>
public static class AppData
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SteamStatResetter");

    private static string SettingsPath => Path.Combine(Folder, "settings.json");

    public static string HistoryPath => Path.Combine(Folder, "reset-history.log");

    public static Settings LoadSettings()
    {
        try
        {
            using var stream = File.OpenRead(SettingsPath);
            return JsonSerializer.Deserialize(stream, SettingsJson.Default.Settings) ?? new Settings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Settings();
        }
    }

    public static void SaveSettings(Settings settings)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, SettingsJson.Default.Settings));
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
