using CommunityToolkit.Mvvm.ComponentModel;
using SteamStatResetter.Services;

namespace SteamStatResetter.ViewModels;

public enum RowState { Idle, Working, Succeeded, Failed }

public sealed partial class GameRow : ObservableObject
{
    public GameRow(OwnedGame game, bool isProtected)
    {
        Game = game;
        IsProtected = isProtected;
        AchievementsNote = game.HasStats ? "" : "—";
        Status = "";
    }

    public OwnedGame Game { get; }
    public uint AppId => Game.AppId;
    public string Name => Game.Name;
    public int PlaytimeMinutes => Game.PlaytimeMinutes;
    public DateTimeOffset? LastPlayed => Game.LastPlayed;
    public bool HasStats => Game.HasStats;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Protected games can never be ticked or reset. Persisted in settings.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTick))]
    public partial bool IsProtected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AchievementsText), nameof(UnlockedSortKey), nameof(CompletionPercent), nameof(CompletionText))]
    public partial AchievementCount? Achievements { get; set; }

    /// <summary>Shown instead of a count while loading or when the count is unavailable.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AchievementsText))]
    public partial string AchievementsNote { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; }

    [ObservableProperty]
    public partial RowState State { get; set; }

    public bool CanTick => !IsProtected;

    public string PlaytimeText => FormatPlaytime(PlaytimeMinutes);

    public string LastPlayedText => LastPlayed?.LocalDateTime.ToString("yyyy-MM-dd") ?? "never";

    public string AchievementsText => Achievements switch
    {
        { Total: 0 } => "none",
        { } a => $"{a.Unlocked} / {a.Total}",
        null => AchievementsNote,
    };

    public double? CompletionPercent => Achievements is { Total: > 0 } a ? 100.0 * a.Unlocked / a.Total : null;

    public string CompletionText => CompletionPercent is { } p ? $"{p:0}%" : "";

    public int UnlockedSortKey => Achievements?.Unlocked ?? -1;

    partial void OnIsProtectedChanged(bool value)
    {
        if (value) IsSelected = false;
    }

    partial void OnIsSelectedChanged(bool value)
    {
        if (value && IsProtected) IsSelected = false;
    }

    public static string FormatPlaytime(int minutes) => minutes switch
    {
        0 => "0 m",
        < 60 => $"{minutes} m",
        _ => $"{minutes / 60.0:0.#} h",
    };
}
