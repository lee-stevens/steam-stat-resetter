using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SteamStatResetter.ViewModels;

public enum AchievementFilter { Any, SomeUnlocked, NoneUnlocked, Complete, Incomplete, NoAchievements, Unknown }

public enum LastPlayedFilter { Any, Never, Within7Days, Within30Days, WithinYear, NotIn30Days, NotInYear, NotIn3Years }

public enum ResetStatusFilter { Any, NotReset, Succeeded, Failed }

public sealed record Choice<T>(T Value, string Label);

/// <summary>The library filters shown in the sidebar. Raises <see cref="Changed"/> whenever any of them changes.</summary>
public sealed partial class GameFilter : ObservableObject
{
    private bool _suspended;

    public GameFilter() => Clear();

    public event EventHandler? Changed;

    public static IReadOnlyList<Choice<AchievementFilter>> AchievementChoices { get; } =
    [
        new(AchievementFilter.Any, "Any"),
        new(AchievementFilter.SomeUnlocked, "At least one unlocked"),
        new(AchievementFilter.NoneUnlocked, "None unlocked"),
        new(AchievementFilter.Complete, "100% complete"),
        new(AchievementFilter.Incomplete, "Not complete"),
        new(AchievementFilter.NoAchievements, "Game has no achievements"),
        new(AchievementFilter.Unknown, "Count unavailable"),
    ];

    public static IReadOnlyList<Choice<LastPlayedFilter>> LastPlayedChoices { get; } =
    [
        new(LastPlayedFilter.Any, "Any time"),
        new(LastPlayedFilter.Never, "Never played"),
        new(LastPlayedFilter.Within7Days, "In the last 7 days"),
        new(LastPlayedFilter.Within30Days, "In the last 30 days"),
        new(LastPlayedFilter.WithinYear, "In the last year"),
        new(LastPlayedFilter.NotIn30Days, "Not in the last 30 days"),
        new(LastPlayedFilter.NotInYear, "Not in the last year"),
        new(LastPlayedFilter.NotIn3Years, "Not in the last 3 years"),
    ];

    public static IReadOnlyList<Choice<ResetStatusFilter>> StatusChoices { get; } =
    [
        new(ResetStatusFilter.Any, "Any"),
        new(ResetStatusFilter.NotReset, "Not reset this session"),
        new(ResetStatusFilter.Succeeded, "Reset succeeded"),
        new(ResetStatusFilter.Failed, "Reset failed"),
    ];

    /// <summary>Name text, or a list of App IDs separated by commas or spaces.</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; }

    [ObservableProperty]
    public partial bool OnlyWithStats { get; set; }

    [ObservableProperty]
    public partial bool OnlyTicked { get; set; }

    [ObservableProperty]
    public partial bool HideProtected { get; set; }

    [ObservableProperty]
    public partial AchievementFilter Achievements { get; set; }

    [ObservableProperty]
    public partial string MinCompletion { get; set; }

    [ObservableProperty]
    public partial string MaxCompletion { get; set; }

    [ObservableProperty]
    public partial string MinPlaytimeHours { get; set; }

    [ObservableProperty]
    public partial string MaxPlaytimeHours { get; set; }

    [ObservableProperty]
    public partial LastPlayedFilter LastPlayed { get; set; }

    [ObservableProperty]
    public partial ResetStatusFilter Status { get; set; }

    [MemberNotNull(nameof(SearchText), nameof(MinCompletion), nameof(MaxCompletion), nameof(MinPlaytimeHours), nameof(MaxPlaytimeHours))]
    public void Clear()
    {
        _suspended = true;
        SearchText = "";
        OnlyWithStats = true;
        OnlyTicked = false;
        HideProtected = false;
        Achievements = AchievementFilter.Any;
        MinCompletion = "";
        MaxCompletion = "";
        MinPlaytimeHours = "";
        MaxPlaytimeHours = "";
        LastPlayed = LastPlayedFilter.Any;
        Status = ResetStatusFilter.Any;
        _suspended = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Matches(GameRow row, DateTimeOffset now)
    {
        if (OnlyWithStats && !row.HasStats) return false;
        if (OnlyTicked && !row.IsSelected) return false;
        if (HideProtected && row.IsProtected) return false;
        if (!MatchesAchievements(row)) return false;

        if (TryParse(MinCompletion, out var minPct) && !(row.CompletionPercent >= minPct)) return false;
        if (TryParse(MaxCompletion, out var maxPct) && !(row.CompletionPercent <= maxPct)) return false;
        if (TryParse(MinPlaytimeHours, out var minHours) && row.PlaytimeMinutes < minHours * 60) return false;
        if (TryParse(MaxPlaytimeHours, out var maxHours) && row.PlaytimeMinutes > maxHours * 60) return false;

        if (!MatchesLastPlayed(row.LastPlayed, now)) return false;
        if (!MatchesStatus(row.State)) return false;
        return MatchesSearch(row);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!_suspended) Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool MatchesAchievements(GameRow row) => Achievements switch
    {
        AchievementFilter.SomeUnlocked => row.Achievements is { Unlocked: > 0 },
        AchievementFilter.NoneUnlocked => row.Achievements is { Total: > 0, Unlocked: 0 },
        AchievementFilter.Complete => row.Achievements is { Total: > 0 } a && a.Unlocked == a.Total,
        AchievementFilter.Incomplete => row.Achievements is { Total: > 0 } a && a.Unlocked < a.Total,
        AchievementFilter.NoAchievements => row.Achievements is { Total: 0 } || !row.HasStats,
        AchievementFilter.Unknown => row.HasStats && row.Achievements is null,
        _ => true,
    };

    private bool MatchesLastPlayed(DateTimeOffset? lastPlayed, DateTimeOffset now)
    {
        var age = now - lastPlayed;
        return LastPlayed switch
        {
            LastPlayedFilter.Never => lastPlayed is null,
            LastPlayedFilter.Within7Days => age <= TimeSpan.FromDays(7),
            LastPlayedFilter.Within30Days => age <= TimeSpan.FromDays(30),
            LastPlayedFilter.WithinYear => age <= TimeSpan.FromDays(365),
            LastPlayedFilter.NotIn30Days => age is null || age > TimeSpan.FromDays(30),
            LastPlayedFilter.NotInYear => age is null || age > TimeSpan.FromDays(365),
            LastPlayedFilter.NotIn3Years => age is null || age > TimeSpan.FromDays(3 * 365),
            _ => true,
        };
    }

    private bool MatchesStatus(RowState state) => Status switch
    {
        ResetStatusFilter.NotReset => state is RowState.Idle,
        ResetStatusFilter.Succeeded => state is RowState.Succeeded,
        ResetStatusFilter.Failed => state is RowState.Failed,
        _ => true,
    };

    private bool MatchesSearch(GameRow row)
    {
        var term = SearchText.Trim();
        if (term.Length == 0) return true;

        var parts = term.Split([',', ' ', ';', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.All(p => uint.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
            return parts.Contains(row.AppId.ToString(CultureInfo.InvariantCulture));

        return row.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase);
    }

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
        || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
