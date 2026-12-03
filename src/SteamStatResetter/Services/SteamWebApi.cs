using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace SteamStatResetter.Services;

public sealed record OwnedGame(uint AppId, string Name, int PlaytimeMinutes, DateTimeOffset? LastPlayed, bool HasStats);

public sealed record AchievementCount(int Unlocked, int Total);

/// <summary>Reads the account's library and achievement progress from the public Steam Web API.</summary>
public sealed class SteamWebApi(string apiKey)
{
    private const string BaseUrl = "https://api.steampowered.com";

    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    public async Task<IReadOnlyList<OwnedGame>> GetOwnedGamesAsync(ulong steamId, CancellationToken ct)
    {
        var url = $"{BaseUrl}/IPlayerService/GetOwnedGames/v1/?key={Uri.EscapeDataString(apiKey)}&steamid={steamId}" +
                  "&include_appinfo=1&include_played_free_games=1&skip_unvetted_apps=0";

        using var response = await Http.GetAsync(url, ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("Steam rejected the Web API key.");
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync(SteamJson.Default.OwnedGamesEnvelope, ct);
        var games = body?.Response.Games
            ?? throw new InvalidOperationException("Steam returned no games. Check the SteamID and that the API key belongs to this account.");

        return games
            .Select(g => new OwnedGame(
                g.AppId,
                string.IsNullOrWhiteSpace(g.Name) ? $"App {g.AppId}" : g.Name,
                g.PlaytimeForever,
                g.LastPlayed > 0 ? DateTimeOffset.FromUnixTimeSeconds(g.LastPlayed) : null,
                g.HasCommunityVisibleStats))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Unlocked/total achievements, or (0, 0) for a game with no achievements.</summary>
    public async Task<AchievementCount> GetAchievementCountAsync(ulong steamId, uint appId, CancellationToken ct)
    {
        var url = $"{BaseUrl}/ISteamUserStats/GetPlayerAchievements/v1/?key={Uri.EscapeDataString(apiKey)}&steamid={steamId}&appid={appId}";

        for (var attempt = 1; ; attempt++)
        {
            using var response = await Http.GetAsync(url, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < 4)
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
                continue;
            }

            // Errors such as "Requested app has no stats" arrive as 400 with a JSON body.
            var body = await response.Content.ReadFromJsonAsync(SteamJson.Default.PlayerStatsEnvelope, ct);
            var stats = body?.PlayerStats ?? throw new HttpRequestException($"HTTP {(int)response.StatusCode}");

            if (!stats.Success)
            {
                if (stats.Error?.Contains("no stats", StringComparison.OrdinalIgnoreCase) == true)
                    return new AchievementCount(0, 0);
                throw new HttpRequestException(stats.Error ?? $"HTTP {(int)response.StatusCode}");
            }

            var achievements = stats.Achievements ?? [];
            return new AchievementCount(achievements.Count(a => a.Achieved != 0), achievements.Count);
        }
    }
}

internal sealed record OwnedGamesEnvelope([property: JsonPropertyName("response")] OwnedGamesResponse Response);

internal sealed record OwnedGamesResponse([property: JsonPropertyName("games")] List<OwnedGameDto>? Games);

internal sealed record OwnedGameDto(
    [property: JsonPropertyName("appid")] uint AppId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("playtime_forever")] int PlaytimeForever,
    [property: JsonPropertyName("rtime_last_played")] long LastPlayed,
    [property: JsonPropertyName("has_community_visible_stats")] bool HasCommunityVisibleStats);

internal sealed record PlayerStatsEnvelope([property: JsonPropertyName("playerstats")] PlayerStats? PlayerStats);

internal sealed record PlayerStats(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("achievements")] List<AchievementDto>? Achievements);

internal sealed record AchievementDto([property: JsonPropertyName("achieved")] int Achieved);

[JsonSerializable(typeof(OwnedGamesEnvelope))]
[JsonSerializable(typeof(PlayerStatsEnvelope))]
internal sealed partial class SteamJson : JsonSerializerContext;
